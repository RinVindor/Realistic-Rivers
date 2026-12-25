using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using RealisticRivers.Core;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace RealisticRivers.Testing
{
    /// <summary>
    /// The trees of a world map: reads the tree blocks of each chunk column the map reads, tells the trees apart
    /// (<see cref="TreeFinder"/>), and lists and counts them with the climate and ground they stand on. Only trees that
    /// grew count: logs placed by players are other blocks.
    /// </summary>
    public sealed class WorldMapTrees
    {
        private const int ChunkSize = TreeColumn.Size;

        /// <summary>Chunk columns along a side of the squares trees are found in, one square at a time.</summary>
        public const int SquareColumns = 4;

        /// <summary>Blocks looked down through a tree or a building for the ground.</summary>
        private const int MaxDescent = 64;

        /// <summary>The attribute the game's axes follow through a tree: only blocks of grown trees have it.</summary>
        private const string TreeAttribute = "treeFellingGroupCode";

        /// <summary>Lower than this many blocks, a tree is counted as a shrub or young tree.</summary>
        private const int LowTree = 4;

        /// <summary>Trees up to this height have their own number in the height counts; taller ones share the last.</summary>
        private const int MaxHeight = 511;

        private static readonly double[] TemperatureBands = { -10, -5, 0, 5, 10, 15, 20, 25 };
        private static readonly double[] RainBands = { 0.15, 0.3, 0.45, 0.6, 0.75, 0.9 };
        private static readonly double[] ForestBands = { 0.05, 0.2, 0.4, 0.6, 0.8 };
        private static readonly double[] HeightBands = { 0, 5, 25, 50, 100, 150, 200 };

        private const string Dry = "none";

        /// <summary>What a tree's foot stands on.</summary>
        private readonly record struct Site(string Ground, string Water, float Temperature, float Rainfall, float Forest, float Fertility);

        /// <summary>Climate and height of the ground at one spot of the map's CSV grid.</summary>
        public readonly record struct LandSpot(int X, int Z, int HeightAboveSea, bool Dry, float Temperature, float Rainfall, float Forest);

        private sealed class Square
        {
            public int Awaited { get; set; }
            public bool Searched { get; set; }
            public TreeColumn[] Columns { get; } = new TreeColumn[SquareColumns * SquareColumns];
        }

        private readonly List<TreePart> parts = new();
        private readonly Dictionary<int, int> partOfBlock = new();
        private readonly List<Site> sites = new();
        private readonly List<FoundTree> trees = new();
        private readonly Dictionary<(int X, int Z), Square> squares = new();
        private readonly TreeFinder finder;
        private int looseTrunkBlocks;

        /// <param name="columns">Every chunk column that will be handed to <see cref="Read"/> or <see cref="Skip"/>.</param>
        public WorldMapTrees(IEnumerable<(int X, int Z)> columns)
        {
            finder = new TreeFinder(parts);
            foreach ((int x, int z) in columns)
            {
                (int X, int Z) at = SquareOf(x, z);
                if (!squares.TryGetValue(at, out Square square))
                {
                    squares[at] = square = new Square();
                }

                square.Awaited++;
            }
        }

        /// <summary>The square of <see cref="SquareColumns"/> x <see cref="SquareColumns"/> chunk columns a column lies in.</summary>
        public static (int X, int Z) SquareOf(int chunkX, int chunkZ) => (chunkX / SquareColumns, chunkZ / SquareColumns);

        /// <summary>A column that cannot be read; its neighbours' trees need not wait for it.</summary>
        public void Skip(int chunkX, int chunkZ)
        {
            Done(chunkX, chunkZ, null);
        }

        public void Read(IBlockAccessor blocks, IMapChunk mapChunk, int chunkX, int chunkZ)
        {
            var column = new TreeColumn();
            var pos = new BlockPos(0, 0, 0);
            int mapTop = blocks.MapSizeY - 1;
            for (int index = 0; index < ChunkSize * ChunkSize; index++)
            {
                int localX = index % ChunkSize;
                int localZ = index / ChunkSize;
                pos.Set(chunkX * ChunkSize + localX, 0, chunkZ * ChunkSize + localZ);
                int ground = GroundUnder(blocks, pos, mapChunk.WorldGenTerrainHeightMap[index], mapTop);
                column.Ground[index] = (short)ground;
                pos.Y = ground + 1;
                while (pos.Y <= mapTop && blocks.GetBlock(pos, BlockLayersAccess.Fluid).IsLiquid())
                {
                    pos.Y++;
                }

                column.WaterTop[index] = (short)(pos.Y > ground + 1 ? pos.Y - 1 : -1);

                // Some trees let the rain through (bamboo, ferns), so the rain height alone does not end the search.
                int rain = mapChunk.RainHeightMap[index];
                for (int y = ground + 1; y <= mapTop; y++)
                {
                    pos.Y = y;
                    Block block = blocks.GetBlock(pos, BlockLayersAccess.Solid);
                    if (block.BlockId == 0)
                    {
                        if (y > rain)
                        {
                            break;
                        }

                        continue;
                    }

                    int part = PartOf(block);
                    if (part < 0)
                    {
                        continue;
                    }

                    column.Blocks.Add(TreeColumn.Pack(localX, y, localZ, part));
                    if (y == ground + 1 && parts[part].Trunk)
                    {
                        column.Feet.Add(new TreeFoot(TreeColumn.Pack(localX, y, localZ, 0), sites.Count));
                        sites.Add(SiteOf(blocks, pos));
                    }
                }
            }

            Done(chunkX, chunkZ, column);
        }

        /// <summary>
        /// The top ground block of a column. The height map can count a trunk sunk into the soil as ground, and lags
        /// behind ground dug away or filled up since.
        /// </summary>
        private int GroundUnder(IBlockAccessor blocks, BlockPos pos, int from, int mapTop)
        {
            int y = from;
            pos.Y = Math.Min(y + 1, mapTop);
            while (y < mapTop && y - from < MaxDescent && IsGround(blocks.GetBlock(pos, BlockLayersAccess.Solid)))
            {
                y++;
                pos.Y = Math.Min(y + 1, mapTop);
            }

            if (y > from)
            {
                return y;
            }

            pos.Y = y;
            while (y > 1 && from - y < MaxDescent)
            {
                if (IsGround(blocks.GetBlock(pos, BlockLayersAccess.Solid)))
                {
                    return y;
                }

                y--;
                pos.Y = y;
            }

            return from;
        }

        /// <summary>Loose stones are of stone too, but lie on the ground.</summary>
        private static bool IsGround(Block block)
        {
            return PlantTestRun.IsGround(block.BlockMaterial) && block.SideSolid[BlockFacing.UP.Index];
        }

        private static Site SiteOf(IBlockAccessor blocks, BlockPos foot)
        {
            ClimateCondition climate = blocks.GetClimateAt(foot, EnumGetClimateMode.WorldGenValues, 0);
            string ground = blocks.GetBlock(foot.DownCopy(), BlockLayersAccess.Solid).FirstCodePart();
            return climate == null
                ? new Site(ground, WaterAround(blocks, foot), float.NaN, float.NaN, float.NaN, float.NaN)
                : new Site(ground, WaterAround(blocks, foot), climate.Temperature, climate.WorldgenRainfall, climate.ForestDensity, climate.Fertility);
        }

        /// <summary>The kind of water beside a trunk, which itself takes the place of water.</summary>
        private static string WaterAround(IBlockAccessor blocks, BlockPos foot)
        {
            var beside = new BlockPos(foot.dimension);
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    beside.Set(foot.X + dx, foot.Y, foot.Z + dz);
                    Block fluid = blocks.GetBlock(beside, BlockLayersAccess.Fluid);
                    if (fluid.IsLiquid())
                    {
                        return fluid.LiquidCode == "saltwater" ? "salt" : "fresh";
                    }
                }
            }

            return Dry;
        }

        private int PartOf(Block block)
        {
            if (partOfBlock.TryGetValue(block.BlockId, out int known))
            {
                return known;
            }

            int part = -1;
            string wood = block.Attributes?[TreeAttribute].AsString();
            if (!string.IsNullOrEmpty(wood))
            {
                // Leaves carry a number before the wood that tells neighbouring trees apart for the axe.
                bool trunk = block.BlockMaterial == EnumBlockMaterial.Wood;
                var named = new TreePart(wood.TrimStart('0', '1', '2', '3', '4', '5', '6', '7', '8', '9'), trunk, trunk ? string.Empty : block.Variant["wood"] ?? block.FirstCodePart());
                part = parts.IndexOf(named);
                if (part < 0 && parts.Count < TreeColumn.MaxParts)
                {
                    part = parts.Count;
                    parts.Add(named);
                }
            }

            partOfBlock[block.BlockId] = part;
            return part;
        }

        private void Done(int chunkX, int chunkZ, TreeColumn column)
        {
            (int X, int Z) at = SquareOf(chunkX, chunkZ);
            Square square = squares[at];
            square.Columns[chunkZ % SquareColumns * SquareColumns + chunkX % SquareColumns] = column;
            square.Awaited--;
            if (square.Awaited > 0)
            {
                return;
            }

            // Crowns reach into the squares around, so a square is searched once those are read too, and let go once
            // every square around it has been searched.
            foreach ((int X, int Z) near in Around(at))
            {
                if (squares.TryGetValue(near, out Square ready) && !ready.Searched && Around(near).All(IsRead))
                {
                    Search(near, ready);
                }
            }

            foreach ((int X, int Z) near in Around(at).SelectMany(Around).Distinct().ToList())
            {
                if (squares.TryGetValue(near, out Square used) && used.Searched && Around(near).All(IsSearched))
                {
                    Array.Clear(used.Columns);
                }
            }
        }

        private bool IsRead((int X, int Z) at) => !squares.TryGetValue(at, out Square square) || square.Awaited == 0;

        private bool IsSearched((int X, int Z) at) => !squares.TryGetValue(at, out Square square) || square.Searched;

        private static IEnumerable<(int X, int Z)> Around((int X, int Z) at)
        {
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    yield return (at.X + dx, at.Z + dz);
                }
            }
        }

        private void Search((int X, int Z) at, Square square)
        {
            const int side = SquareColumns + 2;
            square.Searched = true;
            int firstX = at.X * SquareColumns - 1;
            int firstZ = at.Z * SquareColumns - 1;
            var window = new TreeColumn[side * side];
            for (int i = 0; i < window.Length; i++)
            {
                int chunkX = firstX + i % side;
                int chunkZ = firstZ + i / side;
                if (chunkX >= 0 && chunkZ >= 0 && squares.TryGetValue(SquareOf(chunkX, chunkZ), out Square holds))
                {
                    window[i] = holds.Columns[chunkZ % SquareColumns * SquareColumns + chunkX % SquareColumns];
                }
            }

            trees.AddRange(finder.Find(window, side, firstX * ChunkSize, firstZ * ChunkSize));
            looseTrunkBlocks += finder.LooseTrunkBlocks;
        }

        /// <summary>Height of the tallest tree over each pixel of a map, 0 where none stands.</summary>
        public short[] HeightMap(int originX, int originZ, int pixels, int scale)
        {
            var heights = new short[pixels * pixels];
            foreach (FoundTree tree in trees)
            {
                double centreX = (tree.X + 0.5 - originX) / scale;
                double centreZ = (tree.Z + 0.5 - originZ) / scale;
                double reach = Math.Max(0.5, tree.CrownWidth / 2 / scale);
                for (int z = Math.Max(0, (int)(centreZ - reach)); z <= Math.Min(pixels - 1, (int)(centreZ + reach)); z++)
                {
                    for (int x = Math.Max(0, (int)(centreX - reach)); x <= Math.Min(pixels - 1, (int)(centreX + reach)); x++)
                    {
                        bool under = (x + 0.5 - centreX) * (x + 0.5 - centreX) + (z + 0.5 - centreZ) * (z + 0.5 - centreZ) <= reach * reach;
                        if (under || (x == (int)centreX && z == (int)centreZ))
                        {
                            heights[z * pixels + x] = (short)Math.Max(heights[z * pixels + x], tree.Height);
                        }
                    }
                }
            }

            return heights;
        }

        /// <summary>Trees standing in each cell of a grid over the map, and the height of the tallest of them.</summary>
        public (int[] Count, int[] Tallest) PerCell(int originX, int originZ, int cellsPerSide, int cellBlocks)
        {
            var count = new int[cellsPerSide * cellsPerSide];
            var tallest = new int[cellsPerSide * cellsPerSide];
            foreach (FoundTree tree in trees)
            {
                int cell = (tree.Z - originZ) / cellBlocks * cellsPerSide + (tree.X - originX) / cellBlocks;
                count[cell]++;
                tallest[cell] = Math.Max(tallest[cell], tree.Height);
            }

            return (count, tallest);
        }

        /// <summary>Writes every tree on a line of its own.</summary>
        public void WriteList(string path, int seaLevel)
        {
            var culture = CultureInfo.InvariantCulture;
            using var file = new StreamWriter(path);
            file.WriteLine("x,z,ground,above_sea,height,crown_width,trunk_blocks,wood,leaves,standing_on,water_depth,water,temperature_c,rainfall,forest_density,fertility");
            foreach (FoundTree tree in trees.OrderBy(tree => tree.Z).ThenBy(tree => tree.X))
            {
                Site site = sites[tree.Note];
                file.WriteLine(string.Create(culture, $"{tree.X},{tree.Z},{tree.Ground},{tree.Ground - seaLevel},{tree.Height},{tree.CrownWidth:0.0},{tree.TrunkBlocks},{tree.Wood},{tree.Leaves},{site.Ground},{tree.WaterDepth},{(tree.WaterDepth > 0 ? site.Water : Dry)},{site.Temperature:0.0},{site.Rainfall:0.00},{site.Forest:0.00},{site.Fertility:0.00}"));
            }
        }

        /// <summary>Counts of the trees by kind, height, climate and ground, for the map's report.</summary>
        /// <param name="land">Spots spread evenly over the mapped land, to tell how much land each climate has.</param>
        /// <param name="blocksPerSpot">Blocks of land each spot stands for.</param>
        public string Describe(IReadOnlyList<LandSpot> land, double blocksPerSpot, int seaLevel)
        {
            var culture = CultureInfo.InvariantCulture;
            var lines = new StringBuilder();
            if (trees.Count == 0)
            {
                return "Trees: none found." + Environment.NewLine;
            }

            double dryBlocks = land.Count(spot => spot.Dry) * blocksPerSpot;
            string density = dryBlocks > 0 ? string.Create(culture, $", {trees.Count(tree => tree.WaterDepth == 0) * ChunkSize * ChunkSize / dryBlocks:0.0} per chunk of dry land, not counting those in water") : string.Empty;
            lines.AppendLine(culture, $"Trees: {trees.Count} standing{density}; {trees.Count(tree => tree.Height < LowTree)} of them lower than {LowTree} blocks (shrubs and young trees). Height is counted from the ground to the top leaf.");
            lines.AppendLine("  By wood (count; height median, 90th percentile, tallest):");
            foreach (IGrouping<string, FoundTree> kind in trees.GroupBy(tree => tree.Wood).OrderByDescending(kind => kind.Count()))
            {
                List<FoundTree> byHeight = kind.OrderBy(tree => tree.Height).ToList();
                FoundTree tallest = byHeight[^1];
                lines.AppendLine(culture, $"    {kind.Key}: {byHeight.Count}; {byHeight[byHeight.Count / 2].Height}, {byHeight[(int)(byHeight.Count * 0.9)].Height}, {tallest.Height} at /tp ={tallest.X} ={tallest.Ground + 2} ={tallest.Z}");
            }

            lines.AppendLine("  Trees per chunk of dry land, and their median height, by:");
            AppendBands(lines, "temperature (C)", TemperatureBands, land, spot => spot.Temperature, tree => sites[tree.Note].Temperature, blocksPerSpot);
            AppendBands(lines, "rainfall (0-1)", RainBands, land, spot => spot.Rainfall, tree => sites[tree.Note].Rainfall, blocksPerSpot);
            AppendBands(lines, "the game's forest density (0-1)", ForestBands, land, spot => spot.Forest, tree => sites[tree.Note].Forest, blocksPerSpot);
            AppendBands(lines, "blocks above sea", HeightBands, land, spot => spot.HeightAboveSea, tree => tree.Ground - seaLevel, blocksPerSpot);
            lines.AppendLine("  Standing on: " + string.Join(", ", trees.GroupBy(tree => sites[tree.Note].Ground).OrderByDescending(kind => kind.Count()).Select(kind => string.Create(culture, $"{kind.Key} {kind.Count()}"))) + ".");
            List<FoundTree> wet = trees.Where(tree => tree.WaterDepth > 0).ToList();
            lines.Append(culture, $"  Standing in water: {wet.Count}");
            lines.AppendLine(wet.Count > 0 ? " (" + string.Join(", ", wet.GroupBy(tree => tree.Wood).OrderByDescending(kind => kind.Count()).Select(kind => string.Create(culture, $"{kind.Key} {kind.Count()}"))) + ")." : ".");
            lines.AppendLine(culture, $"  Trunk blocks that belong to no tree on the ground: {looseTrunkBlocks} (felled or damaged trees, or trees rooted outside the map).");
            return lines.ToString();
        }

        private void AppendBands(StringBuilder lines, string label, double[] edges, IReadOnlyList<LandSpot> land, System.Func<LandSpot, double> ofSpot, System.Func<FoundTree, double> ofTree, double blocksPerSpot)
        {
            var culture = CultureInfo.InvariantCulture;
            var spots = new int[edges.Length + 1];
            var heights = new int[edges.Length + 1][];
            for (int band = 0; band <= edges.Length; band++)
            {
                heights[band] = new int[MaxHeight + 1];
            }

            foreach (LandSpot spot in land)
            {
                double at = ofSpot(spot);
                if (spot.Dry && !double.IsNaN(at))
                {
                    spots[BandOf(edges, at)]++;
                }
            }

            foreach (FoundTree tree in trees)
            {
                double at = ofTree(tree);
                if (tree.WaterDepth == 0 && !double.IsNaN(at))
                {
                    heights[BandOf(edges, at)][Math.Clamp(tree.Height, 0, MaxHeight)]++;
                }
            }

            lines.Append(culture, $"    {label}:");
            for (int band = 0; band <= edges.Length; band++)
            {
                if (spots[band] == 0)
                {
                    continue;
                }

                string name = band == 0 ? string.Create(culture, $"under {edges[0]}") : band == edges.Length ? string.Create(culture, $"{edges[^1]} and over") : string.Create(culture, $"{edges[band - 1]} to {edges[band]}");
                int count = heights[band].Sum();
                double perChunk = count * ChunkSize * ChunkSize / (spots[band] * blocksPerSpot);
                lines.Append(culture, $" {name}: {perChunk:0.0}{(count > 0 ? string.Create(culture, $" (height {MedianOf(heights[band], count)})") : string.Empty)};");
            }

            lines.AppendLine();
        }

        private static int BandOf(double[] edges, double at)
        {
            int band = Array.FindIndex(edges, edge => at < edge);
            return band < 0 ? edges.Length : band;
        }

        private static int MedianOf(int[] counts, int total)
        {
            int passed = 0;
            int height = 0;
            while (passed + counts[height] <= total / 2)
            {
                passed += counts[height];
                height++;
            }

            return height;
        }
    }
}
