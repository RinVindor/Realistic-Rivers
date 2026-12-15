using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using RealisticRivers.Core;
using RealisticRivers.Planner;
using RealisticRivers.Vanilla;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RealisticRivers.Commands
{
    /// <summary>Admin and test commands under /realisticrivers.</summary>
    public sealed class RiversCommands
    {
        public const string RootCommand = "realisticrivers";
        private const string DataFolder = "RealisticRivers";
        private const int DetailCellSize = 32;
        private const int VerifyStep = 8;

        private readonly RiverPlannerSystem planner;
        private readonly ICoreServerAPI api;

        public RiversCommands(RiverPlannerSystem planner, ICoreServerAPI api)
        {
            this.planner = planner;
            this.api = api;
        }

        public void Register()
        {
            CommandArgumentParsers parsers = api.ChatCommands.Parsers;
            api.ChatCommands.Create(RootCommand)
                .WithDescription("Realistic Rivers planner tools")
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("status")
                    .WithDescription("Shows whether the river planner is running and the state of the basin map")
                    .HandleWith(OnStatus)
                .EndSubCommand()
                .BeginSubCommand("map")
                    .WithDescription("Draws the whole-world basin map, or with 'detail' a close map around you, as a PNG in the game's data folder")
                    .WithArgs(parsers.OptionalWord("detail"))
                    .HandleWith(OnMap)
                .EndSubCommand()
                .BeginSubCommand("here")
                    .WithDescription("Shows the planned basin, river size and predicted terrain where you stand")
                    .RequiresPlayer()
                    .HandleWith(OnHere)
                .EndSubCommand()
                .BeginSubCommand("verify")
                    .WithDescription("Compares predicted terrain height and rock with the loaded chunks around you")
                    .RequiresPlayer()
                    .WithArgs(parsers.OptionalInt("radiusChunks", 3))
                    .HandleWith(OnVerify)
                .EndSubCommand();
        }

        private TextCommandResult OnStatus(TextCommandCallingArgs args)
        {
            planner.TryStart();
            if (planner.UnavailableReason != null)
            {
                return TextCommandResult.Success("River planner is off: " + planner.UnavailableReason + ".");
            }

            VanillaWorldgenSettings settings = planner.Settings;
            var report = new StringBuilder();
            report.AppendLine($"River planner is on. World {settings.MapSizeX} x {settings.MapSizeZ} blocks, height {settings.MapSizeY}, sea level {settings.SeaLevel}.");
            report.Append("Basin map: ").Append(planner.BasinMapState()).Append('.');
            return TextCommandResult.Success(report.ToString());
        }

        private TextCommandResult OnMap(TextCommandCallingArgs args)
        {
            planner.TryStart();
            if (planner.UnavailableReason != null)
            {
                return TextCommandResult.Error("River planner is off: " + planner.UnavailableReason + ".");
            }

            string kind = args[0] as string;
            Vec3d position = args.Caller.Pos;
            IServerPlayer player = args.Caller.Player as IServerPlayer;
            int groupId = args.Caller.FromChatGroupId;
            string folder = api.GetOrCreateDataPath(DataFolder);

            if (string.Equals(kind, "detail", StringComparison.OrdinalIgnoreCase))
            {
                if (position == null)
                {
                    return TextCommandResult.Error("The detail map is drawn around a player; run it in game.");
                }

                int sizeKm = planner.Config.DetailMapSizeKm;
                planner.RunInBackground(() => DrawDetailMap(folder, position, sizeKm), message => Reply(player, groupId, message));
                return TextCommandResult.Success($"Drawing a {sizeKm} km detail map around you; this can take a minute.");
            }

            BasinMap basin = planner.BasinMapIfReady;
            if (basin == null)
            {
                return TextCommandResult.Error("The basin map is " + planner.BasinMapState() + "; try again shortly.");
            }

            planner.RunInBackground(() => DrawBasinMap(folder, basin, position), message => Reply(player, groupId, message));
            return TextCommandResult.Success("Drawing the basin map.");
        }

        private string DrawBasinMap(string folder, BasinMap basin, Vec3d position)
        {
            PlanningGrid grid = basin.Grid;
            int pixelsPerCell = Math.Max(1, 1000 / Math.Max(grid.Width, grid.Height));
            TerrainMapImage image = TerrainMapImage.Render(grid.Width, grid.Height, grid.Heights, grid.Sea, grid.Receivers, grid.DrainageKm2,
                Math.Max(planner.Config.MapMinRiverKm2, grid.CellAreaKm2 * 8), planner.Settings.SeaLevel, planner.Settings.MapSizeY, grid.CellSize, pixelsPerCell);
            if (position != null)
            {
                image.Marker(position.X / grid.CellSize, position.Z / grid.CellSize);
            }

            string path = Path.Combine(folder, "basinmap.png");
            PngWriter.Write(path, image.Width, image.Height, image.Rgb);
            return $"Basin map saved to {path} ({grid.Width} x {grid.Height} cells of {grid.CellSize} blocks; red cross = you).";
        }

        private string DrawDetailMap(string folder, Vec3d position, int sizeKm)
        {
            var watch = Stopwatch.StartNew();
            int cells = sizeKm * 1000 / DetailCellSize;
            int half = cells * DetailCellSize / 2;
            int originX = Math.Max(0, (int)position.X - half);
            int originZ = Math.Max(0, (int)position.Z - half);
            var grid = new PlanningGrid(originX, originZ, DetailCellSize, cells, cells);
            grid.Sample(planner.Sampler, true, planner.Config.EffectiveThreads(), default);
            grid.Route(true);

            int pixelsPerCell = Math.Max(1, 1024 / cells);
            TerrainMapImage image = TerrainMapImage.Render(grid.Width, grid.Height, grid.Heights, grid.Sea, grid.Receivers, grid.DrainageKm2,
                planner.Config.MapMinRiverKm2, planner.Settings.SeaLevel, planner.Settings.MapSizeY, grid.CellSize, pixelsPerCell);
            image.Marker((position.X - originX) / DetailCellSize, (position.Z - originZ) / DetailCellSize);

            string path = Path.Combine(folder, $"detailmap_{(int)position.X}_{(int)position.Z}.png");
            PngWriter.Write(path, image.Width, image.Height, image.Rgb);
            double largest = 0;
            foreach (double area in grid.DrainageKm2)
            {
                largest = Math.Max(largest, area);
            }

            return $"Detail map saved to {path} ({sizeKm} km across, {DetailCellSize}-block cells, drawn in {watch.Elapsed.TotalSeconds:0.0} s; largest drainage inside {largest:0.#} km², not counting water from outside the map).";
        }

        private TextCommandResult OnHere(TextCommandCallingArgs args)
        {
            planner.TryStart();
            if (planner.UnavailableReason != null)
            {
                return TextCommandResult.Error("River planner is off: " + planner.UnavailableReason + ".");
            }

            BlockPos pos = args.Caller.Pos.AsBlockPos;
            var report = new StringBuilder();
            report.AppendLine($"At x {pos.X}, z {pos.Z}:");

            BasinMap basin = planner.BasinMapIfReady;
            if (basin == null)
            {
                report.AppendLine("Basin map: " + planner.BasinMapState() + ".");
            }
            else
            {
                AppendBasinCell(report, basin.Grid, pos);
            }

            var noise = new WorldgenNoiseSet(planner.Settings);
            ColumnEstimate column = planner.Sampler.ExactColumn(noise, pos.X, pos.Z);
            int actualSurface = ActualSurfaceY(pos.X, pos.Z, out int actualRockY, out string actualRock);
            report.Append($"Predicted vanilla surface y {column.SurfaceY}");
            report.AppendLine(actualSurface >= 0 ? $", actual y {actualSurface}." : " (chunk not loaded).");
            string landform = planner.Settings.Landforms.LandFormsByIndex[column.LandformIndex].Code;
            report.AppendLine($"Landform: {landform}. Rain: {column.Rain}/255. Salt water: {(column.SaltWater ? "yes" : "no")}.");

            int[] rocks = planner.Rocks.RockColumn(noise, pos.X, pos.Z, column.SurfaceY);
            int rockY = actualRockY >= 0 && actualRockY < rocks.Length ? actualRockY : column.SurfaceY;
            string predictedRock = RockSampler.RockName(api.World, rocks[Math.Clamp(rockY, 0, rocks.Length - 1)]);
            report.Append($"Predicted rock at y {rockY}: {predictedRock}");
            report.Append(actualRockY >= 0 ? $", actual {actualRock}." : ".");
            return TextCommandResult.Success(report.ToString());
        }

        private static void AppendBasinCell(StringBuilder report, PlanningGrid grid, BlockPos pos)
        {
            int cell = grid.CellAt(pos.X, pos.Z);
            if (cell < 0)
            {
                report.AppendLine("Outside the basin map.");
                return;
            }

            if (grid.Sea[cell])
            {
                report.AppendLine($"Basin map cell ({grid.CellSize} blocks): open sea.");
                return;
            }

            double wetArea = grid.WetDrainageKm2[cell];
            double discharge = RiverHydraulics.Discharge(wetArea);
            report.AppendLine($"Basin map cell ({grid.CellSize} blocks): est. height {grid.Heights[cell]:0}, drains {grid.DrainageKm2[cell]:0} km² ({wetArea:0} km² rain-weighted), flows {FlowDirection(grid, cell)}.");
            report.AppendLine($"A river leaving this cell: about {discharge:0.#} m³/s, {RiverHydraulics.Width(discharge):0} blocks wide, {RiverHydraulics.Depth(discharge):0.#} deep.");
        }

        private static string FlowDirection(PlanningGrid grid, int cell)
        {
            int receiver = grid.Receivers[cell];
            if (receiver == FlowRouting.NoReceiver)
            {
                return "off the map";
            }

            int dx = receiver % grid.Width - cell % grid.Width;
            int dz = receiver / grid.Width - cell / grid.Width;
            string northSouth = dz < 0 ? "north" : dz > 0 ? "south" : "";
            string eastWest = dx > 0 ? "east" : dx < 0 ? "west" : "";
            return northSouth + eastWest;
        }

        private TextCommandResult OnVerify(TextCommandCallingArgs args)
        {
            planner.TryStart();
            if (planner.UnavailableReason != null)
            {
                return TextCommandResult.Error("River planner is off: " + planner.UnavailableReason + ".");
            }

            int radius = Math.Clamp((int)args[0], 0, 16);
            BlockPos center = args.Caller.Pos.AsBlockPos;
            int centerChunkX = center.X / 32;
            int centerChunkZ = center.Z / 32;
            var samples = new List<VerifySample>();
            for (int chunkX = centerChunkX - radius; chunkX <= centerChunkX + radius; chunkX++)
            {
                for (int chunkZ = centerChunkZ - radius; chunkZ <= centerChunkZ + radius; chunkZ++)
                {
                    if (chunkX < 0 || chunkZ < 0 || api.WorldManager.GetMapChunk(chunkX, chunkZ) == null)
                    {
                        continue;
                    }

                    for (int dx = VerifyStep / 2; dx < 32; dx += VerifyStep)
                    {
                        for (int dz = VerifyStep / 2; dz < 32; dz += VerifyStep)
                        {
                            int x = chunkX * 32 + dx;
                            int z = chunkZ * 32 + dz;
                            int surface = ActualSurfaceY(x, z, out int rockY, out string rock);
                            if (surface >= 0)
                            {
                                samples.Add(new VerifySample { X = x, Z = z, ActualY = surface, ActualRockY = rockY, ActualRock = rock });
                            }
                        }
                    }
                }
            }

            if (samples.Count == 0)
            {
                return TextCommandResult.Error("No loaded chunks around you.");
            }

            IServerPlayer player = args.Caller.Player as IServerPlayer;
            int groupId = args.Caller.FromChatGroupId;
            planner.RunInBackground(() => CompareSamples(samples), message => Reply(player, groupId, message));
            return TextCommandResult.Success($"Comparing {samples.Count} columns with the prediction.");
        }

        private string CompareSamples(List<VerifySample> samples)
        {
            var noise = new WorldgenNoiseSet(planner.Settings);
            int exact = 0;
            int close = 0;
            long totalError = 0;
            int rockChecked = 0;
            int rockMatched = 0;
            VerifySample worst = samples[0];
            int worstError = -1;
            foreach (VerifySample sample in samples)
            {
                ColumnEstimate column = planner.Sampler.ExactColumn(noise, sample.X, sample.Z);
                int error = Math.Abs(column.SurfaceY - sample.ActualY);
                totalError += error;
                if (error == 0)
                {
                    exact++;
                }

                if (error <= 2)
                {
                    close++;
                }

                if (error > worstError)
                {
                    worstError = error;
                    worst = sample;
                    worst.PredictedY = column.SurfaceY;
                }

                if (sample.ActualRockY >= 0 && sample.ActualRockY <= column.SurfaceY)
                {
                    int[] rocks = planner.Rocks.RockColumn(noise, sample.X, sample.Z, column.SurfaceY);
                    rockChecked++;
                    if (RockSampler.RockName(api.World, rocks[sample.ActualRockY]) == sample.ActualRock)
                    {
                        rockMatched++;
                    }
                }
            }

            int count = samples.Count;
            var report = new StringBuilder();
            report.AppendLine($"Checked {count} columns. Surface height: {100.0 * exact / count:0.#}% exact, {100.0 * close / count:0.#}% within 2 blocks, mean error {(double)totalError / count:0.##} blocks.");
            report.AppendLine($"Largest miss: x {worst.X}, z {worst.Z}, predicted y {worst.PredictedY}, actual y {worst.ActualY}.");
            report.Append(rockChecked > 0 ? $"Top rock: {100.0 * rockMatched / rockChecked:0.#}% of {rockChecked} columns match." : "Top rock: no exposed rock found to compare.");
            return report.ToString();
        }

        /// <summary>
        /// Top of the natural ground (rock, soil, gravel, sand) in a loaded column, ignoring plants, snow, ice and water,
        /// plus the first rock block at or below it. -1 when the chunk is not loaded.
        /// </summary>
        private int ActualSurfaceY(int x, int z, out int rockY, out string rockName)
        {
            rockY = -1;
            rockName = null;
            IMapChunk mapChunk = api.WorldManager.GetMapChunk(x / 32, z / 32);
            if (mapChunk == null)
            {
                return -1;
            }

            IBlockAccessor blocks = api.World.BlockAccessor;
            int startY = Math.Min(api.WorldManager.MapSizeY - 1, mapChunk.RainHeightMap[(z % 32) * 32 + (x % 32)] + 1);
            var pos = new BlockPos(x, startY, z);
            int surface = -1;
            for (int y = startY; y > 0; y--)
            {
                pos.Y = y;
                Block block = blocks.GetBlock(pos);
                if (IsGround(block))
                {
                    surface = y;
                    break;
                }
            }

            if (surface < 0)
            {
                return -1;
            }

            for (int y = surface; y > Math.Max(0, surface - 24); y--)
            {
                pos.Y = y;
                Block block = blocks.GetBlock(pos);
                if (block?.Code != null && block.Code.Path.StartsWith("rock-", StringComparison.Ordinal))
                {
                    rockY = y;
                    rockName = block.Code.Path.Substring("rock-".Length);
                    break;
                }
            }

            return surface;
        }

        private static bool IsGround(Block block)
        {
            if (block == null || block.BlockId == 0)
            {
                return false;
            }

            switch (block.BlockMaterial)
            {
                case EnumBlockMaterial.Stone:
                case EnumBlockMaterial.Soil:
                case EnumBlockMaterial.Gravel:
                case EnumBlockMaterial.Sand:
                case EnumBlockMaterial.Ore:
                case EnumBlockMaterial.Mantle:
                    return true;
                default:
                    return false;
            }
        }

        private static void Reply(IServerPlayer player, int groupId, string message)
        {
            player?.SendMessage(groupId, message, EnumChatType.CommandSuccess);
        }

        private struct VerifySample
        {
            public int X;
            public int Z;
            public int ActualY;
            public int PredictedY;
            public int ActualRockY;
            public string ActualRock;
        }
    }
}
