using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using RealisticRivers.Commands;
using RealisticRivers.Core;
using RealisticRivers.Gen;
using RealisticRivers.Landscape;
using RealisticRivers.Planner;
using RealisticRivers.Terrain;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RealisticRivers.Testing
{
    /// <summary>
    /// Generates the land around a position and counts what grows on it: trees by kind and by distance from the nearest
    /// planned river, dune grass, heath, reeds and grass. Writes a top-down map PNG and a text report to the game's data
    /// folder, to see whether riversides and coasts are planted as meant.
    /// </summary>
    public sealed class PlantTestRun
    {
        private const int ChunkSize = 32;
        private const int StallLimitSeconds = 180;

        /// <summary>Blocks looked down through a tree's crown for the ground.</summary>
        private const int CrownDepth = 60;

        /// <summary>Upper edges of the bands trees are counted in, in blocks from the nearest river's edge; one more band holds the rest.</summary>
        private static readonly int[] Bands = { 15, 30, 60, 110 };

        private readonly RiverPlannerSystem planner;
        private readonly ICoreServerAPI api;
        private readonly int radiusChunks;
        private readonly Action<string> report;
        private readonly Action onFinished;
        private int centreChunkX;
        private int centreChunkZ;
        private int expected;
        private int loaded;
        private long watchdog;
        private DateTime lastProgress;
        private bool finished;
        private int beachColumns;
        private int treesOnBeaches;

        /// <summary>Every tree found, as CSV: where it stands, its wood and its distance band.</summary>
        private readonly StringBuilder list = new StringBuilder();

        public PlantTestRun(RiverPlannerSystem planner, ICoreServerAPI api, int radiusChunks, Action<string> report, Action onFinished)
        {
            this.planner = planner;
            this.api = api;
            this.radiusChunks = Math.Clamp(radiusChunks, 1, 32);
            this.report = report;
            this.onFinished = onFinished;
        }

        public void Start(int x, int z)
        {
            centreChunkX = x / ChunkSize;
            centreChunkZ = z / ChunkSize;
            int side = 2 * radiusChunks + 1;
            expected = side * side;
            lastProgress = DateTime.UtcNow;
            report($"Plant test: generating {expected} chunk columns around x {x}, z {z}.");
            for (int dz = -radiusChunks; dz <= radiusChunks; dz++)
            {
                for (int dx = -radiusChunks; dx <= radiusChunks; dx++)
                {
                    api.WorldManager.LoadChunkColumnPriority(centreChunkX + dx, centreChunkZ + dz, new ChunkLoadOptions { KeepLoaded = true, OnLoaded = OnColumnLoaded });
                }
            }

            watchdog = api.Event.RegisterGameTickListener(OnWatchdog, 5000);
        }

        private void OnColumnLoaded()
        {
            lastProgress = DateTime.UtcNow;
            if (Interlocked.Increment(ref loaded) == expected)
            {
                api.Event.EnqueueMainThreadTask(Collect, "realisticrivers-planttest");
            }
        }

        private void OnWatchdog(float deltaSeconds)
        {
            if (!finished && (DateTime.UtcNow - lastProgress).TotalSeconds > StallLimitSeconds)
            {
                report($"Plant test: chunk generation stalled at {loaded} of {expected} columns; checking what is there.");
                Collect();
            }
        }

        private void Collect()
        {
            if (finished)
            {
                return;
            }

            finished = true;
            api.Event.UnregisterGameTickListener(watchdog);
            int side = (2 * radiusChunks + 1) * ChunkSize;
            int originX = (centreChunkX - radiusChunks) * ChunkSize;
            int originZ = (centreChunkZ - radiusChunks) * ChunkSize;
            var rgb = new byte[side * side * 3];
            var trees = new Dictionary<string, int>();
            var plants = new Dictionary<string, int>();
            var bandTrees = new int[Bands.Length + 1];
            list.Clear();
            list.Append("x,y,z,wood,band\n");
            var bandLand = new int[Bands.Length + 1];
            var heights = new int[side * side];
            var colours = new (byte R, byte G, byte B)[side * side];
            for (int i = 0; i < side * side; i++)
            {
                int x = originX + i % side;
                int z = originZ + i / side;
                (heights[i], colours[i]) = Read(x, z, trees, plants, bandTrees, bandLand);
            }

            for (int i = 0; i < side * side; i++)
            {
                // Light from the north-west shows the lie of the ground.
                int behind = i % side > 0 && i >= side ? heights[i - side - 1] : heights[i];
                double light = Math.Clamp(1 + 0.09 * (heights[i] - behind), 0.6, 1.3);
                rgb[3 * i] = (byte)Math.Clamp(colours[i].R * light, 0, 255);
                rgb[3 * i + 1] = (byte)Math.Clamp(colours[i].G * light, 0, 255);
                rgb[3 * i + 2] = (byte)Math.Clamp(colours[i].B * light, 0, 255);
            }

            string path = Path.Combine(api.GetOrCreateDataPath(RiversCommands.DataFolder), $"planttest_{planner.Settings.Seed}_{centreChunkX * ChunkSize}_{centreChunkZ * ChunkSize}");
            string summary = Describe(side, trees, plants, bandTrees, bandLand);
            PngWriter.Write(path + ".png", side, side, rgb);
            File.WriteAllText(path + ".txt", summary);
            File.WriteAllText(path + ".csv", list.ToString());
            report(summary.TrimEnd() + $"\nMap and report: {path}.png/.txt/.csv");
            onFinished?.Invoke();
        }

        /// <summary>Counts what stands on a column; returns its ground height and its colour on the map.</summary>
        private (int Ground, (byte R, byte G, byte B) Colour) Read(int x, int z, Dictionary<string, int> trees, Dictionary<string, int> plants, int[] bandTrees, int[] bandLand)
        {
            IMapChunk mapChunk = api.WorldManager.GetMapChunk(x / ChunkSize, z / ChunkSize);
            if (mapChunk == null)
            {
                return (0, (0, 0, 0));
            }

            IBlockAccessor blocks = api.World.BlockAccessor;
            int top = mapChunk.RainHeightMap[z % ChunkSize * ChunkSize + x % ChunkSize];
            var pos = new BlockPos(x, top, z, 0);
            Block fluid = blocks.GetBlock(pos, BlockLayersAccess.Fluid);
            if (fluid.IsLiquid() || fluid.BlockMaterial == EnumBlockMaterial.Ice)
            {
                return (top, fluid.LiquidCode == "saltwater" ? ((byte)52, (byte)92, (byte)150) : ((byte)70, (byte)130, (byte)200));
            }

            bool crown = false;
            Block block = blocks.GetBlock(pos, BlockLayersAccess.Solid);
            for (int down = 0; down < CrownDepth && pos.Y > 1 && !IsGround(block.BlockMaterial); down++)
            {
                crown |= block.BlockMaterial == EnumBlockMaterial.Leaves || block.BlockMaterial == EnumBlockMaterial.Wood;
                pos.Y--;
                block = blocks.GetBlock(pos, BlockLayersAccess.Solid);
            }

            int ground = pos.Y;
            pos.Y++;
            Block standing = blocks.GetBlock(pos, BlockLayersAccess.Solid);
            int band = BandOf(x, z);
            bandLand[band]++;
            bool beach = IsBeach(x, z);
            beachColumns += beach ? 1 : 0;
            string code = standing.Code?.Path ?? string.Empty;
            if (code.StartsWith("log-", StringComparison.Ordinal) || code.StartsWith("logsection-", StringComparison.Ordinal))
            {
                // One tree for each trunk's first column; thick trunks stand on several.
                if (!TrunkBeside(blocks, pos))
                {
                    string wood = standing.Variant["wood"] ?? code;
                    trees[wood] = trees.GetValueOrDefault(wood) + 1;
                    bandTrees[band]++;
                    list.Append(CultureInfo.InvariantCulture, $"{x},{pos.Y},{z},{wood},{band}\n");
                    treesOnBeaches += beach ? 1 : 0;
                }
            }
            else if (standing.BlockMaterial == EnumBlockMaterial.Plant)
            {
                string kind = standing.FirstCodePart() == "flower" || standing.FirstCodePart() == "tallplant" ? standing.FirstCodePart(1) : standing.FirstCodePart();
                plants[kind] = plants.GetValueOrDefault(kind) + 1;
            }

            return (ground, ColourOf(crown, block, standing));
        }

        private bool IsBeach(int x, int z)
        {
            return planner.Ground is OwnLandGround ground && ground.Land.Shores != null && ground.ShoreAt(x, z).Feature is Shores.Feature.Beach or Shores.Feature.Barrier;
        }

        private static bool TrunkBeside(IBlockAccessor blocks, BlockPos pos)
        {
            return blocks.GetBlock(pos.WestCopy()).BlockMaterial == EnumBlockMaterial.Wood || blocks.GetBlock(pos.NorthCopy()).BlockMaterial == EnumBlockMaterial.Wood;
        }

        /// <summary>Whether a block of this material is the ground plants stand on, not something standing on it.</summary>
        internal static bool IsGround(EnumBlockMaterial material)
        {
            return material == EnumBlockMaterial.Soil || material == EnumBlockMaterial.Sand || material == EnumBlockMaterial.Gravel || material == EnumBlockMaterial.Stone;
        }

        private static (byte R, byte G, byte B) ColourOf(bool crown, Block ground, Block standing)
        {
            if (crown)
            {
                return (38, 84, 40);
            }

            switch (standing.FirstCodePart())
            {
                case "dunegrass":
                    return (120, 170, 60);
                case "tallplant":
                    return (60, 130, 90);
                case "flower":
                    return (170, 90, 170);
            }

            bool grassy = ground.Variant["grasscoverage"] is string cover && cover != "none";
            return ground.BlockMaterial switch
            {
                EnumBlockMaterial.Sand => (222, 205, 150),
                EnumBlockMaterial.Gravel => (165, 160, 150),
                EnumBlockMaterial.Stone => (130, 125, 120),
                _ => grassy ? (standing.BlockId != 0 ? ((byte)140, (byte)175, (byte)95) : ((byte)160, (byte)185, (byte)115)) : ((byte)150, (byte)120, (byte)85),
            };
        }

        /// <summary>The distance band of a column (see <see cref="Bands"/>).</summary>
        private int BandOf(int x, int z)
        {
            RiverColumn river = planner.Tiles.GetForBlock(x, z).QueryRiverside(x, z);
            int band = river.Found ? Array.FindIndex(Bands, edge => river.DistanceFromEdge < edge) : -1;
            return band < 0 ? Bands.Length : band;
        }

        private string Describe(int side, Dictionary<string, int> trees, Dictionary<string, int> plants, int[] bandTrees, int[] bandLand)
        {
            RiversideForestSystem riverside = api.ModLoader.GetModSystem<RiversideForestSystem>();
            CoastPlantSystem coast = api.ModLoader.GetModSystem<CoastPlantSystem>();
            var summary = new StringBuilder();
            summary.AppendLine($"Plant test: {side} x {side} blocks around x {centreChunkX * ChunkSize}, z {centreChunkZ * ChunkSize}, seed {planner.Settings.Seed}; riverside forest {(planner.World.RiversideForest ? "on" : "off")}, coast plants {(planner.World.CoastPlants ? "on" : "off")}.");
            summary.AppendLine($"Trees and shrubs: {trees.Values.Sum()} ({List(trees)}).");
            for (int band = 0; band <= Bands.Length; band++)
            {
                string where = band == Bands.Length ? "beyond any riverside" : $"{(band == 0 ? 0 : Bands[band - 1])} to {Bands[band]} blocks from a river";
                double perChunk = bandLand[band] == 0 ? 0 : (double)bandTrees[band] * ChunkSize * ChunkSize / bandLand[band];
                summary.AppendLine($"  {where}: {bandTrees[band]} on {bandLand[band]} land columns, {perChunk:0.0} per chunk of land.");
            }

            summary.AppendLine($"Plants: {List(plants)}.");
            summary.AppendLine($"Added by this mod since the server started: {riverside.TreesGrown} riverside trees, {riverside.ShrubsGrown} riverside shrubs, {riverside.GroundTurned} dry columns turned to grass, {coast.GrassPlanted} tufts of dune grass, {coast.HeathPlanted} coast heath, {coast.ShrubsGrown} coast shrubs. Beach columns kept clear of the game's trees: {api.ModLoader.GetModSystem<BeachTreeSystem>().ColumnsKeptClear}.");
            summary.AppendLine($"Trees on beaches and barrier islands: {treesOnBeaches} on {beachColumns} columns.");
            return summary.ToString();
        }

        private static string List(Dictionary<string, int> counts)
        {
            return counts.Count == 0 ? "none" : string.Join(", ", counts.OrderByDescending(pair => pair.Value).Select(pair => $"{pair.Key} {pair.Value}"));
        }
    }
}
