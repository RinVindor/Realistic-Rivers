using System;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using RealisticRivers.Core;
using RealisticRivers.Gen;
using RealisticRivers.Planner;
using RealisticRivers.Profiling;
using RealisticRivers.Testing;
using RealisticRivers.Vanilla;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RealisticRivers.Commands
{
    /// <summary>Admin and test commands under /realisticrivers.</summary>
    public sealed class RiversCommands
    {
        /// <summary>Subcommand that switches the river water debug tint.</summary>
        private const string TintCommand = "tint";

        /// <summary>Subcommand that starts, stops and saves the gameplay profiler.</summary>
        private const string ProfileCommand = "profile";

        public const string RootCommand = "realisticrivers";
        public const string DataFolder = "RealisticRivers";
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
                    .WithDescription("Shows whether the river planner is running, this world's river settings and planned tiles")
                    .HandleWith(OnStatus)
                .EndSubCommand()
                .BeginSubCommand("map")
                    .WithDescription("Draws the planned rivers of the 16 km tile you are in, or with 'detail' a close drainage map around you, as a PNG in the game's data folder")
                    .WithArgs(parsers.OptionalWord("detail"))
                    .HandleWith(OnMap)
                .EndSubCommand()
                .BeginSubCommand("here")
                    .WithDescription("Shows the nearest planned river and the predicted terrain where you stand")
                    .RequiresPlayer()
                    .HandleWith(OnHere)
                .EndSubCommand()
                .BeginSubCommand("rain")
                    .WithDescription("Shows how much rain falls where you stand and what decides it: the prevailing wind, the distance from the sea and high ground upwind (on worlds whose rain follows the land)")
                    .RequiresPlayer()
                    .HandleWith(OnRain)
                .EndSubCommand()
                .BeginSubCommand("find")
                    .WithDescription("Teleports you to the nearest planned river in your tile at least this many blocks wide")
                    .RequiresPlayer()
                    .WithArgs(parsers.OptionalDouble("minWidth", 4))
                    .HandleWith(OnFind)
                .EndSubCommand()
                .BeginSubCommand("coast")
                    .WithDescription("Teleports you to the dry land at the edge of the sea nearest to the world's spawn, searching out to this many km")
                    .RequiresPlayer()
                    .WithArgs(parsers.OptionalInt("maxKm", 200))
                    .HandleWith(OnCoast)
                .EndSubCommand()
                .BeginSubCommand("mouth")
                    .WithDescription("Teleports you to the bank of the river whose mouth into the sea is nearest to the world's spawn, planning the 16 km tiles out to this many rings around spawn (no chunks generated; about ten seconds a tile)")
                    .RequiresPlayer()
                    .WithArgs(parsers.OptionalInt("radiusTiles", 2))
                    .HandleWith(OnMouth)
                .EndSubCommand()
                .BeginSubCommand("goto")
                    .WithDescription("Teleports you to the nearest mountain summit, plateau, valley floor or fjord shore around you, or (on worlds with coasts shaped by waves) the nearest beach, sea cliff, barrier island, lagoon or estuary, or the shore of the nearest lake above sea level, or (on worlds with volcanoes) the nearest volcano, caldera or cinder cone field, or (on worlds with glacial landforms) the nearest cirque, hanging valley, moraine, drumlin or esker, or (on worlds with them) the nearest mesa, butte, canyon, dune, playa, salt lake, fault scarp, cuesta or escarpment, or (on worlds with limestone country) the nearest sinkhole, limestone tower, swallow hole or spring, or (on worlds whose rain follows the land) the nearest wet coast or rain shadow, or (on worlds with river landforms) the nearest gorge, waterfall, braided reach or oxbow lake, or (on worlds with wetlands) the nearest swamp, marsh, fen, bog, salt marsh or mangrove, or the nearest coastal dunes or a wooded riverside in dry country, searching out to this many km (the land there is built first, a few seconds for each new 16 km tile)")
                    .RequiresPlayer()
                    .WithArgs(parsers.WordRange("kind", GotoKinds), parsers.OptionalInt("radiusKm", 4))
                    .HandleWith(OnGoto)
                .EndSubCommand()
                .BeginSubCommand("testrun")
                    .WithDescription("Generates the land around a river in your tile, then saves a map of what was built and a report to the game's data folder. Target: river (nearest), delta, steep, fall, large or edge")
                    .WithArgs(parsers.OptionalInt("radiusChunks", 16), parsers.OptionalDouble("minWidth", 6), parsers.OptionalWordRange("target", RiverTestRun.Targets))
                    .HandleWith(OnTestRun)
                .EndSubCommand()
                .BeginSubCommand(RiverPlannerSystem.TerrainTarget)
                    .WithDescription("Generates the land around you, then saves a map and a report to the game's data folder: which terrain made it (the mod's own or the game's), ground heights, water, what covers the ground, rocks, caves and ores")
                    .WithArgs(parsers.OptionalInt("radiusChunks", 8))
                    .HandleWith(OnTerrain)
                .EndSubCommand()
                .BeginSubCommand(RiverPlannerSystem.PlantsTarget)
                    .WithDescription("Generates the land around you, then saves a map and a count of what grows there to the game's data folder: trees by kind and by distance from the nearest river, dune grass, heath, reeds and grass")
                    .WithArgs(parsers.OptionalInt("radiusChunks", 8))
                    .HandleWith(OnPlants)
                .EndSubCommand()
                .BeginSubCommand(RiverPlannerSystem.WorldMapTarget)
                    .WithDescription("Saves a map of the land already generated around you (relief, water and its depth, snow, temperature, every tree and its height) with a report, a CSV and a list of the trees to the game's data folder (RealisticRivers/worldmap). Radius in blocks, up to 4096; add 'generate' to generate missing chunks too, or 'explored' (with any radius) to map every area of the world generated so far")
                    .WithArgs(parsers.OptionalInt("radiusBlocks", WorldMapExport.DefaultRadius), parsers.OptionalWord("generate"))
                    .HandleWith(OnWorldMap)
                .EndSubCommand()
                .BeginSubCommand("deltas")
                    .WithDescription("Plans the tiles around you out to this many rings (no chunks generated) and saves a report and map of every river mouth: its size, and whether it got a delta or why not")
                    .WithArgs(parsers.OptionalInt("radiusTiles", 1))
                    .HandleWith(OnDeltas)
                .EndSubCommand()
                .BeginSubCommand("seams")
                    .WithDescription("Checks where rivers cross the edges of the 16 km tile you are in: whether the neighbouring tiles' plans continue them at the same place, size and level")
                    .WithArgs(parsers.OptionalDouble("minWidth", 4))
                    .HandleWith(OnSeams)
                .EndSubCommand()
                .BeginSubCommand(TintCommand)
                    .WithDescription("Turns the light magenta debug tint of this world's river water on or off ('on', 'off', or nothing to switch), in loaded chunks and in chunks generated afterwards")
                    .WithArgs(parsers.OptionalWord("onOrOff"))
                    .HandleWith(OnTint)
                .EndSubCommand()
                .BeginSubCommand(RiverPlannerSystem.VanillaWaterTarget)
                    .WithDescription("Turns this world's river water into the game's own still water ('on'), so the world can be played without this mod: loaded chunks now, chunks within radiusChunks of you as they load, every chunk loaded later, and new rivers. 'off' stops converting (converted water stays). Nothing: show the state")
                    .WithArgs(parsers.OptionalWord("onOrOff"), parsers.OptionalInt("radiusChunks", 0))
                    .HandleWith(OnVanillaWater)
                .EndSubCommand()
                .BeginSubCommand(ProfileCommand)
                    .WithDescription("Records where time goes while playing: slow server ticks and render frames with what they spent their time on, and chunk generation. 'start', 'stop' (saves the report), 'save' (saves it and keeps recording), or nothing to show how the recording is going. Reports go to RealisticRivers/profile in the game's data folder")
                    .WithArgs(parsers.OptionalWord("startStopOrSave"))
                    .HandleWith(OnProfile)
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
            TileCache tiles = planner.Tiles;
            (int held, int ready) = tiles.Counts();
            long carved = api.ModLoader.GetModSystem<RiverCarverSystem>()?.ChunksCarved ?? 0;
            var report = new StringBuilder();
            report.AppendLine($"River planner is on. World {settings.MapSizeX} x {settings.MapSizeZ} blocks, height {settings.MapSizeY}, sea level {settings.SeaLevel}.");
            report.AppendLine($"This world's river settings: {planner.World}.");
            string average = tiles.TilesBuilt > 0 ? $", {tiles.TotalBuildSeconds / tiles.TilesBuilt:0.0} s each on average" : "";
            foreach (string problem in planner.Compatibility?.Problems() ?? Array.Empty<string>())
            {
                report.AppendLine("Warning: " + problem + ".");
            }

            report.Append($"Tiles: {ready} ready, {held - ready} planning; {tiles.TilesBuilt} planned this session{average}. Chunks given rivers this session: {carved}.");
            return TextCommandResult.Success(report.ToString());
        }

        private TextCommandResult OnSeams(TextCommandCallingArgs args)
        {
            planner.TryStart();
            if (planner.UnavailableReason != null)
            {
                return TextCommandResult.Error("River planner is off: " + planner.UnavailableReason + ".");
            }

            Vec3d position = args.Caller.Pos;
            if (position == null)
            {
                return TextCommandResult.Error("Run it in game, standing in the tile to check.");
            }

            double minWidth = (double)args[0];
            IServerPlayer player = args.Caller.Player as IServerPlayer;
            int groupId = args.Caller.FromChatGroupId;
            TileCache tiles = planner.Tiles;
            int tileX = tiles.TileXOf((int)position.X);
            int tileZ = tiles.TileXOf((int)position.Z);
            planner.RunInBackground(() => TileSeams.Describe(tiles, tileX, tileZ, minWidth), message => Reply(player, groupId, message));
            return TextCommandResult.Success("Planning this tile and its four neighbours; the result follows in chat.");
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

            if (position == null)
            {
                return TextCommandResult.Error("The tile map is drawn around a player; run it in game.");
            }

            planner.RunInBackground(() => DrawTileMap(folder, position), message => Reply(player, groupId, message));
            return TextCommandResult.Success("Drawing the planned rivers of your tile; if the tile is not planned yet this takes a few seconds.");
        }

        private string DrawTileMap(string folder, Vec3d position)
        {
            RiverTile tile = planner.Tiles.GetForBlock((int)position.X, (int)position.Z);
            PlanningGrid grid = tile.Grid;
            int pixelsPerCell = Math.Max(1, 1024 / Math.Max(grid.Width, grid.Height));
            TerrainMapImage image = RiverTileImage.Render(tile, planner.Settings.SeaLevel, planner.Settings.MapSizeY, pixelsPerCell);
            image.Marker(RiverTileImage.GridX(grid, position.X), RiverTileImage.GridZ(grid, position.Z));
            string path = Path.Combine(folder, $"tilemap_{tile.TileX}_{tile.TileZ}.png");
            PngWriter.Write(path, image.Width, image.Height, image.Rgb);
            return $"Tile map saved to {path}: {tile.ChainCount} river stretches, {tile.ChunkCountWithRivers} chunks with rivers, planned in {tile.BuildSeconds:0.0} s. White square = tile edge, red cross = you.";
        }

        private string DrawDetailMap(string folder, Vec3d position, int sizeKm)
        {
            var watch = Stopwatch.StartNew();
            int cells = sizeKm * 1000 / DetailCellSize;
            int half = cells * DetailCellSize / 2;
            int originX = Math.Max(0, (int)position.X - half);
            int originZ = Math.Max(0, (int)position.Z - half);
            var grid = new PlanningGrid(originX, originZ, DetailCellSize, cells, cells);
            grid.Sample(planner.Ground, planner.Config.EffectiveThreads(), default);
            grid.Route(true, RiverTilePlanner.OutletKm2(planner.World), planner.Settings.Seed);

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
            int actualSurface = ActualSurfaceY(pos.X, pos.Z, out int actualRockY, out string actualRock);
            IServerPlayer player = args.Caller.Player as IServerPlayer;
            int groupId = args.Caller.FromChatGroupId;
            planner.RunInBackground(() => DescribeHere(pos, actualSurface, actualRockY, actualRock), message => Reply(player, groupId, message));
            return TextCommandResult.Success("Looking up the planned rivers here.");
        }

        private string DescribeHere(BlockPos pos, int actualSurface, int actualRockY, string actualRock)
        {
            var report = new StringBuilder();
            report.AppendLine($"At x {pos.X}, z {pos.Z}:");
            RiverTile tile = planner.Tiles.GetForBlock(pos.X, pos.Z);
            int nearest = tile.NearestPoint(pos.X + 0.5, pos.Z + 0.5, 0, out double distance);
            if (nearest < 0)
            {
                report.AppendLine("No planned river in this tile.");
            }
            else
            {
                double discharge = RiverHydraulics.Discharge(tile.AreaKm2[nearest]);
                report.AppendLine($"Nearest planned river: {distance:0} blocks {Direction(tile.X[nearest] - pos.X, tile.Z[nearest] - pos.Z)}, at x {tile.X[nearest]:0}, z {tile.Z[nearest]:0}.");
                report.AppendLine($"There: {tile.HalfWidth[nearest] * 2:0.#} blocks wide, {tile.Depth[nearest]} deep, water surface y {tile.WaterY[nearest]} (ground y {tile.GroundY[nearest]} after erosion), drains {tile.AreaKm2[nearest]:0.#} km² rain-weighted, about {discharge:0.#} m³/s, flowing {tile.Velocity[nearest]:0.##} m/s on a slope of 1 in {(tile.Slope[nearest] > 0 ? 1 / tile.Slope[nearest] : 9999):0}.");
            }

            RiverColumn column = tile.Query(pos.X, pos.Z);
            if (column.InChannel)
            {
                report.AppendLine(column.Oxbow ? "You are in an oxbow lake, a bend the river has left." : "You are inside its channel.");
            }
            else if (column.NearBelt && column.BeltEdge <= 0)
            {
                report.AppendLine("You are on a gravel bar of a braided reach.");
            }
            else if (column.Found)
            {
                report.AppendLine($"You are on its bank, {column.DistanceFromEdge:0} blocks from the water's edge.");
            }

            var noise = new WorldgenNoiseSet(planner.Settings);
            GroundColumn predicted = planner.Ground.At(pos.X, pos.Z);
            int eroded = planner.ErodedSurface(predicted.Height, pos.X, pos.Z);
            report.Append($"Predicted ground y {predicted.Height}, after erosion y {eroded} ({planner.Tiles.CutAt(pos.X, pos.Z):0.#} blocks cut)");
            report.AppendLine(actualSurface >= 0 ? $", actual y {actualSurface} (after rivers)." : " (chunk not loaded).");
            string landform = planner.Settings.Landforms.LandFormsByIndex[planner.Sampler.ExactColumn(noise, pos.X, pos.Z).LandformIndex].Code;
            report.AppendLine($"Landform: {landform}. Rain: {predicted.Rain}/255. Salt water: {(predicted.SaltWater ? "yes" : "no")}.");
            if (planner.Ground is RealisticRivers.Terrain.OwnLandGround own && own.Land.World.Bedrock != null)
            {
                report.AppendLine($"Bedrock the land was shaped on: {own.Land.World.Bedrock.Describe(pos.X, pos.Z)}.");
            }

            if (planner.Ground is RealisticRivers.Terrain.OwnLandGround iced && iced.Land.World.Glaciers != null)
            {
                RealisticRivers.Landscape.Glaciers glaciers = iced.Land.World.Glaciers;
                float line = glaciers.IceLineAt(pos.X, pos.Z);
                double fjord = iced.Land.World.ShapedWithFjords(pos.X, pos.Z).Fjord;
                report.AppendLine(line >= RealisticRivers.Landscape.Glaciers.NoIce
                    ? $"Ice age: too warm here for glaciers (sea-level temperature {glaciers.SeaLevelTemperatureAt(pos.X, pos.Z):0.#} °C today)."
                    : $"Ice age: snow line about {RealisticRivers.Landscape.Relief.Fit(line, glaciers.Stretched, planner.Settings.MapSizeY, planner.Settings.SeaLevel, planner.World.KeenPeaks):0} blocks above sea level (sea-level temperature {glaciers.SeaLevelTemperatureAt(pos.X, pos.Z):0.#} °C today){(fjord > 0.25 ? "; this is a fjord" : string.Empty)}.");
                if (iced.Land.World.GlacialForms)
                {
                    double ice = iced.Land.World.IceAt(pos.X, pos.Z);
                    int form = iced.Land.GlacialAt(pos.X, pos.Z);
                    string[] names = { null, "a cirque", "a hanging valley", "a moraine", "a drumlin", "an esker" };
                    report.AppendLine($"Ice-age ice here: {(ice > 0.5 ? $"about {ice * (planner.Settings.MapSizeY / 256.0):0} blocks thick" : "none")}{(form > 0 && form < names.Length ? $"; you are on {names[form]}" : string.Empty)}.");
                }
            }

            if (planner.Ground is RealisticRivers.Terrain.OwnLandGround silted && silted.Land.World.Sediment)
            {
                double sediment = silted.Land.World.SedimentAt(pos.X, pos.Z);
                report.AppendLine(sediment >= 0.5
                    ? $"River sediment: about {sediment * (planner.Settings.MapSizeY / 256.0):0} blocks laid here (a fan or filled valley floor)."
                    : "River sediment: none laid here.");
            }

            if (planner.Ground is RealisticRivers.Terrain.OwnLandGround soluble && soluble.Land.Karst != null)
            {
                double limestone = soluble.Land.Karst.LimestoneAt(pos.X, pos.Z);
                string part = soluble.Land.Karst.At(pos.X, pos.Z, true).Kind switch
                {
                    RealisticRivers.Landscape.Karst.Kind.Sinkhole => "; you are in a sinkhole",
                    RealisticRivers.Landscape.Karst.Kind.Hollow => "; you are in a wide hollow of sinkholes run together",
                    RealisticRivers.Landscape.Karst.Kind.Tower => "; you are on a limestone tower",
                    RealisticRivers.Landscape.Karst.Kind.SwallowHole => "; you are in a swallow hole, made for a stream to vanish into",
                    _ => string.Empty,
                };
                report.AppendLine(limestone > RealisticRivers.Landscape.Karst.RockShare ? $"Limestone country{part}." : "No limestone country here.");
            }

            if (planner.Ground is RealisticRivers.Terrain.OwnLandGround soaked && soaked.Land.Wetlands != null)
            {
                report.AppendLine(soaked.WetlandAt(pos.X, pos.Z) switch
                {
                    RealisticRivers.Landscape.Wetlands.Kind.Swamp => "Wetland: a swamp.",
                    RealisticRivers.Landscape.Wetlands.Kind.Marsh => "Wetland: a marsh.",
                    RealisticRivers.Landscape.Wetlands.Kind.Fen => "Wetland: a fen.",
                    RealisticRivers.Landscape.Wetlands.Kind.Bog => "Wetland: a bog.",
                    RealisticRivers.Landscape.Wetlands.Kind.SaltMarsh => "Wetland: a salt marsh.",
                    RealisticRivers.Landscape.Wetlands.Kind.Mangrove => "Wetland: a mangrove.",
                    _ => "Wetland: none here.",
                });
            }

            int[] rocks = planner.Rocks.RockColumn(noise, pos.X, pos.Z, eroded);
            int rockY = actualRockY >= 0 && actualRockY < rocks.Length ? actualRockY : eroded;
            string predictedRock = RockSampler.RockName(api.World, rocks[Math.Clamp(rockY, 0, rocks.Length - 1)]);
            report.Append($"Predicted rock at y {rockY}: {predictedRock}");
            report.Append(actualRockY >= 0 ? $", actual {actualRock}." : ".");
            return report.ToString();
        }

        private TextCommandResult OnFind(TextCommandCallingArgs args)
        {
            planner.TryStart();
            if (planner.UnavailableReason != null)
            {
                return TextCommandResult.Error("River planner is off: " + planner.UnavailableReason + ".");
            }

            double minWidth = Math.Max(0, (double)args[0]);
            IServerPlayer player = args.Caller.Player as IServerPlayer;
            if (player?.Entity == null)
            {
                return TextCommandResult.Error("Run this in game.");
            }

            int groupId = args.Caller.FromChatGroupId;
            Vec3d position = args.Caller.Pos;
            Vec3d target = null;
            planner.RunInBackground(() =>
            {
                RiverTile tile = planner.Tiles.GetForBlock((int)position.X, (int)position.Z);
                int nearest = tile.NearestPoint(position.X, position.Z, minWidth, out double distance);
                if (nearest < 0)
                {
                    return $"No planned river at least {minWidth:0.#} blocks wide in this tile.";
                }

                target = new Vec3d(tile.X[nearest], tile.WaterY[nearest] + 2, tile.Z[nearest]);
                return $"Teleporting {distance:0} blocks to a river {tile.HalfWidth[nearest] * 2:0.#} blocks wide, water at y {tile.WaterY[nearest]}. If the land there is not generated yet it is carved as it loads.";
            }, message =>
            {
                Reply(player, groupId, message);
                if (target != null)
                {
                    player.Entity.TeleportTo(target);
                }
            });

            return TextCommandResult.Success("Searching for a river.");
        }

        private TextCommandResult OnCoast(TextCommandCallingArgs args)
        {
            int maxBlocks = Math.Clamp((int)args[0], 1, 1000) * 1000;
            return TeleportFromSpawn(args, "Searching for the coast nearest to spawn.", (finder, x, z) =>
            {
                ShoreFinder.Spot? spot = finder.NearestCoast(x, z, maxBlocks);
                return spot == null
                    ? (null, $"No sea within {maxBlocks / 1000} km of spawn.")
                    : (spot, $"Teleporting to the coast {spot.Value.Distance / 1000:0.#} km from spawn, at x {spot.Value.X}, z {spot.Value.Z}. If the land there is not generated yet it is made as it loads.");
            });
        }

        private TextCommandResult OnMouth(TextCommandCallingArgs args)
        {
            int rings = Math.Clamp((int)args[0], 0, 4);
            return TeleportFromSpawn(args, "Planning the tiles around spawn to find a river mouth; this can take a minute.", (finder, x, z) =>
            {
                (ShoreFinder.Spot Spot, double WidthBlocks)? found = finder.NearestMouth(x, z, rings);
                return found == null
                    ? (null, $"No planned river reaches the sea within {rings} tile rings of spawn; try a larger radius.")
                    : (found.Value.Spot, $"Teleporting to the bank of a river {found.Value.WidthBlocks:0.#} blocks wide near its mouth into the sea, {found.Value.Spot.Distance / 1000:0.#} km from spawn, at x {found.Value.Spot.X}, z {found.Value.Spot.Z}. If the land there is not generated yet it is made as it loads.");
            });
        }

        /// <summary>Coastal landforms <c>goto</c> finds on worlds with coasts shaped by the waves, by the name typed.</summary>
        private static readonly System.Collections.Generic.Dictionary<string, RealisticRivers.Landscape.Shores.Feature> ShoreKinds = new System.Collections.Generic.Dictionary<string, RealisticRivers.Landscape.Shores.Feature>
        {
            ["beach"] = RealisticRivers.Landscape.Shores.Feature.Beach,
            ["coastdunes"] = RealisticRivers.Landscape.Shores.Feature.Dunes,
            ["cliff"] = RealisticRivers.Landscape.Shores.Feature.Cliff,
            ["barrier"] = RealisticRivers.Landscape.Shores.Feature.Barrier,
            ["lagoon"] = RealisticRivers.Landscape.Shores.Feature.Lagoon,
            ["estuary"] = RealisticRivers.Landscape.Shores.Feature.Estuary,
            ["saltmarsh"] = RealisticRivers.Landscape.Shores.Feature.SaltMarsh,
            ["mangrove"] = RealisticRivers.Landscape.Shores.Feature.Mangrove,
        };

        /// <summary>
        /// Glacial landforms <c>goto</c> finds on worlds with them, by the name typed: the values
        /// <see cref="RealisticRivers.Terrain.SimulatedLand.GlacialAt"/> gives.
        /// </summary>
        private static readonly System.Collections.Generic.Dictionary<string, int> GlacialKinds = new System.Collections.Generic.Dictionary<string, int>
        {
            ["cirque"] = (int)RealisticRivers.Landscape.GlacialLandforms.Form.Cirque,
            ["hanging"] = (int)RealisticRivers.Landscape.GlacialLandforms.Form.HangingValley,
            ["moraine"] = (int)RealisticRivers.Landscape.GlacialLandforms.Form.Moraine,
            ["drumlin"] = 4,
            ["esker"] = 5,
        };

        /// <summary>Dry landforms <c>goto</c> finds on worlds with them (see <see cref="RealisticRivers.Landscape.DryLand"/>).</summary>
        private static readonly string[] AridKinds = { "mesa", "butte", "canyon", "dune", "playa", "saltlake" };

        /// <summary>Scarps <c>goto</c> finds on worlds with them, by the name typed (see <see cref="RealisticRivers.Landscape.Scarps"/>).</summary>
        private static readonly System.Collections.Generic.Dictionary<string, RealisticRivers.Landscape.Scarps.Kind> ScarpKinds = new System.Collections.Generic.Dictionary<string, RealisticRivers.Landscape.Scarps.Kind>
        {
            ["faultscarp"] = RealisticRivers.Landscape.Scarps.Kind.Fault,
            ["cuesta"] = RealisticRivers.Landscape.Scarps.Kind.Cuesta,
            ["escarpment"] = RealisticRivers.Landscape.Scarps.Kind.Escarpment,
        };

        /// <summary>Limestone landforms <c>goto</c> finds on worlds with them (see <see cref="RealisticRivers.Landscape.Karst"/>).</summary>
        private static readonly string[] KarstKinds = { "sinkhole", "tower", "swallowhole", "spring" };

        /// <summary>Volcano kinds <c>goto</c> finds on worlds with volcanoes: any volcano, a caldera, or a cinder cone field.</summary>
        private static readonly string[] VolcanoKinds = { "volcano", "caldera", "cinder" };

        /// <summary>Climates <c>goto</c> finds on worlds whose rain follows the land (see <see cref="RealisticRivers.Landscape.Rainfall"/>).</summary>
        private static readonly string[] RainKinds = { "wetcoast", "rainshadow" };

        /// <summary>River landforms <c>goto</c> finds on worlds with them, by the name typed (see <see cref="RiverForms"/>).</summary>
        private static readonly Dictionary<string, RiverFormKind> RiverFormKinds = new Dictionary<string, RiverFormKind>
        {
            ["gorge"] = RiverFormKind.Gorge,
            ["braided"] = RiverFormKind.Braid,
            ["oxbow"] = RiverFormKind.Oxbow,
            ["waterfall"] = RiverFormKind.Falls,
        };

        /// <summary>Inland wetlands <c>goto</c> finds on worlds with them, by the name typed (see <see cref="RealisticRivers.Landscape.Wetlands"/>).</summary>
        private static readonly System.Collections.Generic.Dictionary<string, RealisticRivers.Landscape.Wetlands.Kind> WetlandKinds = new System.Collections.Generic.Dictionary<string, RealisticRivers.Landscape.Wetlands.Kind>
        {
            ["swamp"] = RealisticRivers.Landscape.Wetlands.Kind.Swamp,
            ["marsh"] = RealisticRivers.Landscape.Wetlands.Kind.Marsh,
            ["fen"] = RealisticRivers.Landscape.Wetlands.Kind.Fen,
            ["bog"] = RealisticRivers.Landscape.Wetlands.Kind.Bog,
        };

        /// <summary>Kinds of place <c>goto</c> takes you to (declared after the shore kinds it lists, which must exist first).</summary>
        private static readonly string[] GotoKinds = LandformSearch.Names.Concat(ShoreKinds.Keys).Append("lake").Concat(VolcanoKinds).Concat(GlacialKinds.Keys).Concat(AridKinds).Concat(ScarpKinds.Keys).Concat(KarstKinds).Concat(RainKinds).Concat(RiverFormKinds.Keys).Concat(WetlandKinds.Keys).Append(RiversideKind).ToArray();

        /// <summary>The <c>goto</c> name of a river with woodland along it in dry country.</summary>
        private const string RiversideKind = "riverside";

        /// <summary>Dryness of the country (see <see cref="RealisticRivers.Landscape.Aridity.Dryness"/>) from which <c>goto riverside</c> takes a river.</summary>
        private const double RiversideDryness = 0.4;

        /// <summary>Narrowest river, in blocks, <c>goto riverside</c> stops at.</summary>
        private const double RiversideWidth = 6;

        /// <summary>Most coastal points a shore search looks at closely before giving up.</summary>
        private const int ShoreChecks = 400;

        /// <summary>Grid spacing of the <c>goto</c> search, in blocks.</summary>
        private const int GotoStep = 64;

        /// <summary>
        /// Finds the nearest lake above sea level (own land's, on worlds that keep them) and stands you on its shore: the
        /// first dry column met walking out of the water from the nearest lake point found on the search grid.
        /// </summary>
        private TextCommandResult GotoLake(TextCommandCallingArgs args, IServerPlayer player)
        {
            if (planner.Ground is not RealisticRivers.Terrain.OwnLandGround own || !own.Land.World.Lakes)
            {
                return TextCommandResult.Error("This world's land has no lakes above sea level: they come with the mod's own terrain, on worlds whose river settings were locked from 0.9.27 on.");
            }

            int radius = Math.Clamp((int)args[1], 1, 16) * 1000;
            int groupId = args.Caller.FromChatGroupId;
            BlockPos pos = args.Caller.Pos.AsBlockPos;
            Vec3d target = null;
            planner.RunInBackground(() =>
            {
                const int step = 32;
                int size = 2 * (radius / step) + 1;
                int originX = pos.X - size / 2 * step;
                int originZ = pos.Z - size / 2 * step;
                own.Prepare(originX, originZ, originX + (size - 1) * step, originZ + (size - 1) * step);
                var lake = new bool[size * size];
                System.Threading.Tasks.Parallel.For(0, size, z =>
                {
                    for (int x = 0; x < size; x++)
                    {
                        lake[z * size + x] = own.At(originX + x * step, originZ + z * step).InLake;
                    }
                });

                int best = -1;
                double bestDistance = double.MaxValue;
                for (int i = 0; i < lake.Length; i++)
                {
                    double dx = i % size - size / 2;
                    double dz = i / size - size / 2;
                    if (lake[i] && dx * dx + dz * dz < bestDistance)
                    {
                        bestDistance = dx * dx + dz * dz;
                        best = i;
                    }
                }

                if (best < 0)
                {
                    return $"No lake above sea level within {radius / 1000} km of you; try a larger radius (up to 16). Lakes are common in valleys the ice-age glaciers filled and in lake districts, and absent from much of the land between.";
                }

                int waterX = originX + best % size * step;
                int waterZ = originZ + best / size * step;
                GroundColumn water = own.At(waterX, waterZ);

                // Walk out of the water towards the player, then any other way, to the first dry column.
                (int X, int Z)? shore = null;
                double toward = Math.Atan2(pos.Z - waterZ, pos.X - waterX);
                for (int turn = 0; turn < 16 && shore == null; turn++)
                {
                    double angle = toward + Math.PI * ((turn + 1) / 2) / 8 * (turn % 2 == 0 ? 1 : -1);
                    for (int k = 1; k <= 3000; k++)
                    {
                        int sx = waterX + (int)Math.Round(Math.Cos(angle) * k);
                        int sz = waterZ + (int)Math.Round(Math.Sin(angle) * k);
                        GroundColumn column = own.At(sx, sz);
                        if (!column.InLake)
                        {
                            if (!column.SaltWater && column.Height >= own.SeaLevel)
                            {
                                shore = (sx, sz);
                            }

                            break;
                        }
                    }
                }

                (int bx, int bz) = shore ?? (waterX, waterZ);
                int groundY = Math.Max(own.At(bx, bz).Height, own.At(bx, bz).LakeTop);
                target = new Vec3d(bx + 0.5, groundY + 2, bz + 0.5);
                double distance = Math.Sqrt((double)(bx - pos.X) * (bx - pos.X) + (double)(bz - pos.Z) * (bz - pos.Z));
                return $"Teleporting {distance / 1000:0.#} km to the shore of a lake at x {bx}, z {bz}: its surface is at y {water.LakeTop}, {water.LakeTop - own.SeaLevel + 1} blocks above the sea, and it is {water.LakeTop - water.Height} blocks deep where it was found (x {waterX}, z {waterZ}). If the land there is not generated yet it is made as it loads.";
            }, message =>
            {
                Reply(player, groupId, message);
                if (target != null)
                {
                    player.Entity.TeleportTo(target);
                }
            });

            return TextCommandResult.Success("Searching for the nearest lake above sea level.");
        }

        /// <summary>
        /// Finds the nearest volcano of a kind (any volcano, a caldera or a cinder cone field) on own land with volcanoes,
        /// and stands you on it: a stratovolcano's or shield's upper flank, a caldera's rim, or beside a cinder cone, on
        /// the side facing where you were.
        /// </summary>
        private TextCommandResult GotoVolcano(TextCommandCallingArgs args, IServerPlayer player, string kindName)
        {
            if (planner.Ground is not RealisticRivers.Terrain.OwnLandGround own || own.Land.Volcanoes == null)
            {
                return TextCommandResult.Error("This world's land has no volcanoes: they come with the mod's own terrain with continents from the plates, on worlds whose river settings were locked from 0.9.33 on.");
            }

            int radius = Math.Clamp((int)args[1], 1, 16) * 1000;
            int groupId = args.Caller.FromChatGroupId;
            BlockPos pos = args.Caller.Pos.AsBlockPos;
            Vec3d target = null;
            planner.RunInBackground(() =>
            {
                RealisticRivers.Landscape.Volcanoes.Volcano found = own.Land.Volcanoes.Near(pos.X, pos.Z, radius).FirstOrDefault(v =>
                    kindName == "caldera" ? v.Kind == RealisticRivers.Landscape.Volcanoes.Kind.Caldera
                    : kindName == "cinder" ? v.Kind == RealisticRivers.Landscape.Volcanoes.Kind.CinderField
                    : true);
                if (found == null)
                {
                    return $"No {(kindName == "cinder" ? "cinder cone field" : kindName)} within {radius / 1000} km of you; try a larger radius (up to 16). Volcanoes stand along island arcs, a few km inland of ranges on coasts where an ocean plate meets a continent, on hotspot islands and in rifts, and are absent from the middle of continents.";
                }

                double cx = found.X;
                double cz = found.Z;
                double reach;
                switch (found.Kind)
                {
                    case RealisticRivers.Landscape.Volcanoes.Kind.Caldera:
                        reach = found.CraterRadius * 1.08;
                        break;
                    case RealisticRivers.Landscape.Volcanoes.Kind.CinderField:
                        RealisticRivers.Landscape.Volcanoes.Cone cone = found.Cones.OrderBy(c => (c.X - pos.X) * (c.X - pos.X) + (c.Z - pos.Z) * (c.Z - pos.Z)).First();
                        cx = cone.X;
                        cz = cone.Z;
                        reach = cone.Radius * 1.25;
                        break;
                    default:
                        reach = found.Radius * 0.4;
                        break;
                }

                double toward = Math.Atan2(pos.Z - cz, pos.X - cx);
                int bx = (int)Math.Round(cx + Math.Cos(toward) * reach);
                int bz = (int)Math.Round(cz + Math.Sin(toward) * reach);
                own.Prepare(bx - 64, bz - 64, bx + 64, bz + 64);
                GroundColumn here = own.At(bx, bz);
                GroundColumn top = own.At((int)Math.Round(cx), (int)Math.Round(cz));
                target = new Vec3d(bx + 0.5, Math.Max(here.Height, here.LakeTop) + 2, bz + 0.5);
                double distance = Math.Sqrt((double)(bx - pos.X) * (bx - pos.X) + (double)(bz - pos.Z) * (bz - pos.Z));
                string age = found.Age.ToString().ToLowerInvariant();
                string setting = found.Setting switch
                {
                    RealisticRivers.Landscape.Continents.VolcanicSetting.IslandArc => "an island arc",
                    RealisticRivers.Landscape.Continents.VolcanicSetting.ContinentalArc => "a continental arc",
                    RealisticRivers.Landscape.Continents.VolcanicSetting.OceanHotspot => "an ocean hotspot",
                    RealisticRivers.Landscape.Continents.VolcanicSetting.LandHotspot => "a hotspot under the continent",
                    _ => "a rift",
                };
                string extra = found.Kind == RealisticRivers.Landscape.Volcanoes.Kind.CinderField
                    ? $"{found.Cones.Length} cones, the one you stand beside {(int)found.Cones.OrderBy(c => (c.X - pos.X) * (c.X - pos.X) + (c.Z - pos.Z) * (c.Z - pos.Z)).First().Height} blocks high"
                    : $"{found.Radius * 2 / 1000:0.#} km across, its {(found.Kind == RealisticRivers.Landscape.Volcanoes.Kind.Caldera ? "rim" : "summit")} up to {found.Height:0} blocks above the land around{(top.InLake ? $", a lake in its {(found.Kind == RealisticRivers.Landscape.Volcanoes.Kind.Caldera ? "caldera" : "crater")} at y {top.LakeTop}" : string.Empty)}";
                return $"Teleporting {distance / 1000:0.#} km to a {age} {found.Name} of {setting} at x {(int)cx}, z {(int)cz}: {extra}. If the land there is not generated yet it is made as it loads.";
            }, message =>
            {
                Reply(player, groupId, message);
                if (target != null)
                {
                    player.Entity.TeleportTo(target);
                }
            });

            return TextCommandResult.Success($"Searching for the nearest {(kindName == "cinder" ? "cinder cone field" : kindName)}.");
        }

        /// <summary>
        /// Finds the nearest coastal landform of a kind: first the coast itself on a coarse grid, then a close look around
        /// its points nearest first, so the shore is built only along the coast that is searched.
        /// </summary>
        private TextCommandResult GotoShore(TextCommandCallingArgs args, IServerPlayer player, string kindName, RealisticRivers.Landscape.Shores.Feature wanted)
        {
            if (planner.Ground is not RealisticRivers.Terrain.OwnLandGround own || own.Land.Shores == null)
            {
                return TextCommandResult.Error("This world's coasts are not shaped by the waves: that needs the mod's own terrain with continents from the plates, on worlds whose river settings were locked from 0.9.26 on.");
            }

            bool tidal = wanted is RealisticRivers.Landscape.Shores.Feature.SaltMarsh or RealisticRivers.Landscape.Shores.Feature.Mangrove;
            if (tidal && own.Land.Wetlands == null)
            {
                return TextCommandResult.Error(NoWetlands);
            }

            string label = kindName == "saltmarsh" ? "salt marsh" : kindName;
            int radius = Math.Clamp((int)args[1], 1, 16) * 1000;
            int groupId = args.Caller.FromChatGroupId;
            BlockPos pos = args.Caller.Pos.AsBlockPos;
            Vec3d target = null;
            planner.RunInBackground(() =>
            {
                int size = 2 * (radius / GotoStep) + 1;
                int originX = pos.X - size / 2 * GotoStep;
                int originZ = pos.Z - size / 2 * GotoStep;
                own.Prepare(originX, originZ, originX + (size - 1) * GotoStep, originZ + (size - 1) * GotoStep);
                var wet = new bool[size * size];
                System.Threading.Tasks.Parallel.For(0, size, z =>
                {
                    for (int x = 0; x < size; x++)
                    {
                        GroundColumn column = own.At(originX + x * GotoStep, originZ + z * GotoStep);
                        wet[z * size + x] = column.SaltWater && column.Height < own.SeaLevel;
                    }
                });

                var coast = new System.Collections.Generic.List<(double Distance, int X, int Z)>();
                for (int z = 1; z < size - 1; z++)
                {
                    for (int x = 1; x < size - 1; x++)
                    {
                        int i = z * size + x;
                        if (wet[i] != wet[i - 1] || wet[i] != wet[i + 1] || wet[i] != wet[i - size] || wet[i] != wet[i + size])
                        {
                            double dx = x - size / 2;
                            double dz = z - size / 2;
                            coast.Add((dx * dx + dz * dz, originX + x * GotoStep, originZ + z * GotoStep));
                        }
                    }
                }

                if (coast.Count == 0)
                {
                    return $"No coast within {radius / 1000} km of you.";
                }

                coast.Sort();
                const int look = 16;
                int checks = 0;
                foreach ((double _, int cx, int cz) in coast)
                {
                    if (++checks > ShoreChecks)
                    {
                        break;
                    }

                    (int X, int Z, int Ground)? hit = null;
                    (int X, int Z, int Ground)? dry = null;
                    for (int dz = -4; dz <= 4 && hit == null; dz++)
                    {
                        for (int dx = -4; dx <= 4; dx++)
                        {
                            int sx = cx + dx * look;
                            int sz = cz + dz * look;
                            (int groundY, RealisticRivers.Landscape.Shores.Feature feature) = own.ShoreAt(sx, sz);
                            if (feature == wanted)
                            {
                                hit = (sx, sz, groundY);
                                break;
                            }
                        }
                    }

                    if (hit == null)
                    {
                        continue;
                    }

                    // Lagoons and estuaries are water: stand on the nearest dry ground beside them.
                    (int bx, int bz, int by) = hit.Value;
                    if (by < own.SeaLevel - 1)
                    {
                        for (int r = 1; r <= 12 && dry == null; r++)
                        {
                            for (int k = 0; k < 8 * r && dry == null; k++)
                            {
                                double angle = Math.PI * 2 * k / (8 * r);
                                int sx = bx + (int)Math.Round(Math.Cos(angle) * r * 8);
                                int sz = bz + (int)Math.Round(Math.Sin(angle) * r * 8);
                                (int groundY, _) = own.ShoreAt(sx, sz);
                                if (groundY >= own.SeaLevel - 1)
                                {
                                    dry = (sx, sz, groundY);
                                }
                            }
                        }

                        if (dry != null)
                        {
                            (bx, bz, by) = dry.Value;
                        }
                    }

                    target = new Vec3d(bx + 0.5, Math.Max(by, own.SeaLevel - 1) + 2, bz + 0.5);
                    double distance = Math.Sqrt((double)(bx - pos.X) * (bx - pos.X) + (double)(bz - pos.Z) * (bz - pos.Z));
                    return $"Teleporting {distance / 1000:0.#} km to a {label} at x {bx}, z {bz}, ground y {by}. If the land there is not generated yet it is made as it loads.";
                }

                return $"No {label} found along the {Math.Min(checks, coast.Count)} nearest coast points within {radius / 1000} km of you; try a larger radius (up to 16) or another stretch of coast.{(tidal ? $" Both grow only on coasts sheltered from the waves (bays, estuaries, behind barriers): mangroves where it is about {RealisticRivers.Landscape.Wetlands.MangroveTemperature:0} °C or warmer at sea level, salt marsh where it is colder." : string.Empty)}";
            }, message =>
            {
                Reply(player, groupId, message);
                if (target != null)
                {
                    player.Entity.TeleportTo(target);
                }
            });

            return TextCommandResult.Success($"Looking for a {label} within {radius / 1000} km; this can take a minute.");
        }

        /// <summary>
        /// Finds the nearest glacial landform of a kind: cirques, hanging valleys and moraines from the tiles' grid of
        /// landforms; drumlins and eskers by a close look around the points that lay under the ice, nearest first.
        /// </summary>
        private TextCommandResult GotoGlacial(TextCommandCallingArgs args, IServerPlayer player, string kindName, int wanted)
        {
            if (planner.Ground is not RealisticRivers.Terrain.OwnLandGround own || !own.Land.World.GlacialForms)
            {
                return TextCommandResult.Error("This world's land has no glacial landforms: they need the mod's own terrain with ice-age glaciers, on worlds whose river settings were locked from 0.9.35 on.");
            }

            int radius = Math.Clamp((int)args[1], 1, 16) * 1000;
            int groupId = args.Caller.FromChatGroupId;
            BlockPos pos = args.Caller.Pos.AsBlockPos;
            Vec3d target = null;
            bool deposit = wanted > (int)RealisticRivers.Landscape.GlacialLandforms.Form.Moraine;
            planner.RunInBackground(() =>
            {
                RealisticRivers.Terrain.SimulatedLand land = own.Land;
                int size = 2 * (radius / GotoStep) + 1;
                int originX = pos.X - size / 2 * GotoStep;
                int originZ = pos.Z - size / 2 * GotoStep;
                own.Prepare(originX, originZ, originX + (size - 1) * GotoStep, originZ + (size - 1) * GotoStep);
                var candidates = new System.Collections.Concurrent.ConcurrentBag<(double Distance, int X, int Z)>();
                System.Threading.Tasks.Parallel.For(0, size, z =>
                {
                    for (int x = 0; x < size; x++)
                    {
                        int bx = originX + x * GotoStep;
                        int bz = originZ + z * GotoStep;
                        bool hit = deposit
                            ? land.World.IceAt(bx, bz) >= RealisticRivers.Landscape.GlacialDeposits.EskerIce * 0.5
                            : (int)land.World.GlacialFormAt(bx, bz) == wanted;
                        if (hit)
                        {
                            double dx = x - size / 2;
                            double dz = z - size / 2;
                            candidates.Add((dx * dx + dz * dz, bx, bz));
                        }
                    }
                });

                var sorted = candidates.ToList();
                sorted.Sort();
                int checks = 0;
                foreach ((double _, int cx, int cz) in sorted)
                {
                    if (++checks > ShoreChecks)
                    {
                        break;
                    }

                    // A dry spot of the landform near the grid point (not in a cirque's tarn, nor a stream's gap).
                    for (int dz = -2; dz <= 2; dz++)
                    {
                        for (int dx = -2; dx <= 2; dx++)
                        {
                            int sx = cx + dx * 16;
                            int sz = cz + dz * 16;
                            if (land.GlacialAt(sx, sz) != wanted)
                            {
                                continue;
                            }

                            GroundColumn column = own.At(sx, sz);
                            if (column.InLake || column.SaltWater || column.Height < own.SeaLevel)
                            {
                                continue;
                            }

                            target = new Vec3d(sx + 0.5, column.Height + 2, sz + 0.5);
                            double distance = Math.Sqrt((double)(sx - pos.X) * (sx - pos.X) + (double)(sz - pos.Z) * (sz - pos.Z));
                            return $"Teleporting {distance / 1000:0.#} km to a{(kindName == "esker" ? "n" : string.Empty)} {(kindName == "hanging" ? "hanging valley" : kindName)} at x {sx}, z {sz}, ground y {column.Height}. If the land there is not generated yet it is made as it loads.";
                        }
                    }
                }

                return $"No {(kindName == "hanging" ? "hanging valley" : kindName)} found within {radius / 1000} km of you. Glacial landforms lie where the ice-age glaciers were: cold mountains, and in cold climates the lowlands too. Try a larger radius (up to 16).";
            }, message =>
            {
                Reply(player, groupId, message);
                if (target != null)
                {
                    player.Entity.TeleportTo(target);
                }
            });

            return TextCommandResult.Success($"Looking for a{(kindName == "esker" ? "n" : string.Empty)} {(kindName == "hanging" ? "hanging valley" : kindName)} within {radius / 1000} km; this can take a minute.");
        }

        /// <summary>Why a world has no wetlands to go to.</summary>
        private const string NoWetlands = "This world's land has no wetlands: they need the mod's own terrain with rivers in valleys, on worlds whose river settings were locked from 0.9.55 on.";

        /// <summary>Takes you to the nearest swamp, marsh, fen or bog. Only the land looked at is built, nearest first.</summary>
        private TextCommandResult GotoWetland(TextCommandCallingArgs args, IServerPlayer player, string kindName, RealisticRivers.Landscape.Wetlands.Kind wanted)
        {
            if (planner.Ground is not RealisticRivers.Terrain.OwnLandGround own || own.Land.Wetlands == null)
            {
                return TextCommandResult.Error(NoWetlands);
            }

            int radius = Math.Clamp((int)args[1], 1, 16) * 1000;
            int groupId = args.Caller.FromChatGroupId;
            BlockPos pos = args.Caller.Pos.AsBlockPos;
            Vec3d target = null;
            planner.RunInBackground(() =>
            {
                (double X, double Z)? found = own.Land.Wetlands.Nearest(wanted, pos.X, pos.Z, radius);
                if (found == null)
                {
                    string where = wanted switch
                    {
                        RealisticRivers.Landscape.Wetlands.Kind.Bog => $"Bogs lie on flat ground with plenty of rain where the mean temperature is below {RealisticRivers.Landscape.Wetlands.WarmestBog:0} °C",
                        RealisticRivers.Landscape.Wetlands.Kind.Fen => $"Fens lie on flat valley floors beside rivers where the mean temperature is below about {RealisticRivers.Landscape.Wetlands.FenTemperature:0} °C",
                        _ => $"Swamps and marshes lie on flat valley floors and lowland with plenty of rain where the mean temperature is above about {RealisticRivers.Landscape.Wetlands.FenTemperature:0} °C",
                    };
                    return $"No {kindName} found within {radius / 1000} km of you; try a larger radius (up to 16). {where}.";
                }

                int x = (int)Math.Round(found.Value.X);
                int z = (int)Math.Round(found.Value.Z);
                int top = Math.Max(own.ShoreHeight(x, z), own.SeaLevel - 1);
                target = new Vec3d(x + 0.5, top + 2, z + 0.5);
                double distance = Math.Sqrt((double)(x - pos.X) * (x - pos.X) + (double)(z - pos.Z) * (z - pos.Z));
                return $"Teleporting {distance / 1000:0.#} km to a {kindName} at x {x}, z {z}, ground y {top}. If the land there is not generated yet it is made as it loads.";
            }, message =>
            {
                Reply(player, groupId, message);
                if (target != null)
                {
                    player.Entity.TeleportTo(target);
                }
            });

            return TextCommandResult.Success($"Looking for a {kindName} within {radius / 1000} km; this can take a minute.");
        }

        /// <summary>
        /// Takes you beside the nearest sinkhole or limestone tower, or beside the nearest swallow hole a planned river
        /// vanishes into, or its spring. Only the land looked at is built; for swallow holes and springs the rivers of
        /// each tile looked at are planned too, nearest tile first.
        /// </summary>
        private TextCommandResult GotoKarst(TextCommandCallingArgs args, IServerPlayer player, string kindName)
        {
            if (planner.Ground is not RealisticRivers.Terrain.OwnLandGround own || own.Land.Karst == null)
            {
                return TextCommandResult.Error("This world's land has no limestone country: it needs the mod's own terrain on worlds whose river settings were locked from 0.9.52 on.");
            }

            int radius = Math.Clamp((int)args[1], 1, 16) * 1000;
            int groupId = args.Caller.FromChatGroupId;
            BlockPos pos = args.Caller.Pos.AsBlockPos;
            string label = kindName == "swallowhole" ? "swallow hole" : kindName == "tower" ? "limestone tower" : kindName;
            Vec3d target = null;
            planner.RunInBackground(() =>
            {
                (double x, double z, string what)? found = kindName is "sinkhole" or "tower"
                    ? BesideLandform(own.Land.Karst, kindName == "tower" ? RealisticRivers.Landscape.Karst.Kind.Tower : RealisticRivers.Landscape.Karst.Kind.Sinkhole, pos, radius)
                    : BesideSunkenRiver(kindName == "spring", pos, radius);
                if (found == null)
                {
                    return $"No {label} found within {radius / 1000} km of you; try a larger radius (up to 16). Limestone country lies in patches on coastal plains, old continental interiors and folded ranges where the climate is not dry; towers stand only where it is about {RealisticRivers.Landscape.Karst.TowerTemperature + 1:0} °C or warmer at sea level.";
                }

                int x = (int)Math.Round(found.Value.x);
                int z = (int)Math.Round(found.Value.z);
                GroundColumn column = own.At(x, z);
                int top = Math.Max(Math.Max(own.ShoreHeight(x, z), column.LakeTop), own.SeaLevel - 1);
                target = new Vec3d(x + 0.5, top + 2, z + 0.5);
                double distance = Math.Sqrt((double)(x - pos.X) * (x - pos.X) + (double)(z - pos.Z) * (z - pos.Z));
                return $"Teleporting {distance / 1000:0.#} km to {found.Value.what}, at x {x}, z {z}, ground y {top}. If the land there is not generated yet it is made as it loads.";
            }, message =>
            {
                Reply(player, groupId, message);
                if (target != null)
                {
                    player.Entity.TeleportTo(target);
                }
            });

            return TextCommandResult.Success($"Looking for a {label} within {radius / 1000} km; this can take a minute.");
        }

        /// <summary>A place just outside the nearest sinkhole or tower, and what it is, or null.</summary>
        private static (double X, double Z, string What)? BesideLandform(RealisticRivers.Landscape.Karst karst, RealisticRivers.Landscape.Karst.Kind kind, BlockPos pos, int radius)
        {
            (double X, double Z, double Radius, double Size)? site = karst.Nearest(kind, pos.X, pos.Z, radius);
            if (site == null)
            {
                return null;
            }

            string size = kind == RealisticRivers.Landscape.Karst.Kind.Tower ? $"a limestone tower about {site.Value.Size:0} blocks high" : $"a sinkhole about {site.Value.Size:0} blocks deep";
            return (site.Value.X + 1.4 * site.Value.Radius, site.Value.Z, $"{size} and up to {2 * site.Value.Radius:0} across (its middle is {1.4 * site.Value.Radius:0} blocks west)");
        }

        /// <summary>The planning tiles any part of which lies within a radius of a position, nearest first, with their distance.</summary>
        private List<(double Distance, int X, int Z)> TilesWithin(BlockPos pos, int radius)
        {
            int size = planner.World.TileSize;
            var tiles = new List<(double Distance, int X, int Z)>();
            for (int tz = (int)Math.Floor((pos.Z - radius) / (double)size); tz <= (int)Math.Floor((pos.Z + radius) / (double)size); tz++)
            {
                for (int tx = (int)Math.Floor((pos.X - radius) / (double)size); tx <= (int)Math.Floor((pos.X + radius) / (double)size); tx++)
                {
                    double dx = Math.Max(0, Math.Max(tx * (double)size - pos.X, pos.X - (tx + 1) * (double)size));
                    double dz = Math.Max(0, Math.Max(tz * (double)size - pos.Z, pos.Z - (tz + 1) * (double)size));
                    if (tx >= 0 && tz >= 0 && dx * dx + dz * dz <= (double)radius * radius)
                    {
                        tiles.Add((Math.Sqrt(dx * dx + dz * dz), tx, tz));
                    }
                }
            }

            tiles.Sort();
            return tiles;
        }

        /// <summary>
        /// Takes you beside the nearest gorge, braided reach or oxbow lake. The rivers of each tile looked at are planned,
        /// nearest tile first.
        /// </summary>
        private TextCommandResult GotoRiverForm(TextCommandCallingArgs args, IServerPlayer player, RiverFormKind kind)
        {
            if (!planner.World.RiverLandforms)
            {
                return TextCommandResult.Error("This world's rivers have no gorges, braided reaches or oxbow lakes: they need a world whose river settings were locked from 0.9.54 on.");
            }

            if (kind == RiverFormKind.Falls && !planner.World.PlungePools)
            {
                return TextCommandResult.Error("This world's waterfalls are not listed: that needs a world whose river settings were locked from 0.9.64 on.");
            }

            int radius = Math.Clamp((int)args[1], 1, 32) * 1000;
            int groupId = args.Caller.FromChatGroupId;
            BlockPos pos = args.Caller.Pos.AsBlockPos;
            string label = RiverFormName(kind);
            Vec3d target = null;
            planner.RunInBackground(() =>
            {
                RiverForm? found = NearestRiverForm(kind, pos, radius);
                if (found == null)
                {
                    return $"No {label} found within {radius / 1000} km of you; try a larger radius (up to 32).";
                }

                int x = (int)Math.Round(found.Value.X);
                int z = (int)Math.Round(found.Value.Z);
                int top = Math.Max(planner.Ground.At(x, z).LakeTop, planner.Ground.SeaLevel - 1);
                target = new Vec3d(x + 0.5, top + 2, z + 0.5);
                double distance = Math.Sqrt((double)(x - pos.X) * (x - pos.X) + (double)(z - pos.Z) * (z - pos.Z));
                return $"Teleporting {distance / 1000:0.#} km to {Describe(found.Value)}, at x {x}, z {z}, ground y {top}. If the land there is not generated yet it is made as it loads.";
            }, message =>
            {
                Reply(player, groupId, message);
                if (target != null)
                {
                    player.Entity.TeleportTo(target);
                }
            });

            return TextCommandResult.Success($"Looking for a {label} within {radius / 1000} km; this can take a minute.");
        }

        private RiverForm? NearestRiverForm(RiverFormKind kind, BlockPos pos, int radius)
        {
            RiverForm? best = null;
            double nearest = radius;
            foreach ((double distance, int tx, int tz) in TilesWithin(pos, radius))
            {
                if (distance >= nearest)
                {
                    break;
                }

                foreach (RiverForm form in planner.Tiles.Get(tx, tz).Forms)
                {
                    double away = Math.Sqrt((form.X - pos.X) * (form.X - pos.X) + (form.Z - pos.Z) * (form.Z - pos.Z));
                    if (form.Kind == kind && away < nearest)
                    {
                        nearest = away;
                        best = form;
                    }
                }
            }

            return best;
        }

        private static string RiverFormName(RiverFormKind kind)
        {
            return kind switch
            {
                RiverFormKind.Oxbow => "oxbow lake",
                RiverFormKind.Braid => "braided reach",
                RiverFormKind.Falls => "waterfall",
                _ => "gorge",
            };
        }

        private static string Describe(RiverForm form)
        {
            return form.Kind switch
            {
                RiverFormKind.Oxbow => $"an oxbow lake {form.Size:0} blocks wide and {form.Length:0} long",
                RiverFormKind.Braid => $"the middle of a braided reach {form.Size:0} blocks wide and {form.Length:0} long",
                RiverFormKind.Falls => $"a waterfall {form.Size:0} blocks high",
                _ => $"the head of a gorge {form.Length:0} blocks long, below falls {form.Size:0} blocks high",
            };
        }

        /// <summary>A place beside the nearest swallow hole a planned river ends in, or beside its spring, and what it is, or null.</summary>
        private (double X, double Z, string What)? BesideSunkenRiver(bool atSpring, BlockPos pos, int radius)
        {
            const int BesideSpring = 12;
            (double X, double Z, string What)? best = null;
            double nearest = radius;
            foreach ((double distance, int tx, int tz) in TilesWithin(pos, radius))
            {
                if (distance >= nearest)
                {
                    break;
                }

                PlanningGrid grid = planner.Tiles.Get(tx, tz).Grid;
                foreach ((SunkenStream stream, int hole, int spring) in grid.Swallowed)
                {
                    // Tiles plan a margin around them: those there belong to the next tile's plan.
                    double x = atSpring ? grid.AnchorX[spring] : stream.X;
                    double z = atSpring ? grid.AnchorZ[spring] : stream.Z;
                    double away = Math.Sqrt((x - pos.X) * (x - pos.X) + (z - pos.Z) * (z - pos.Z));
                    if (away >= nearest || Math.Floor(stream.X / planner.World.TileSize) != tx || Math.Floor(stream.Z / planner.World.TileSize) != tz)
                    {
                        continue;
                    }

                    nearest = away;

                    // The dry valley's end of the hole, towards the spring.
                    double toX = grid.AnchorX[spring] - stream.X;
                    double toZ = grid.AnchorZ[spring] - stream.Z;
                    double beside = 1.1 * RealisticRivers.Landscape.Karst.WidestSwallow / Math.Max(1, Math.Sqrt(toX * toX + toZ * toZ));
                    best = atSpring
                        ? (x + BesideSpring, z, $"a spring, where the stream that vanishes at x {stream.X:0}, z {stream.Z:0} comes back up")
                        : (x + beside * toX, z + beside * toZ, $"a swallow hole a stream draining {grid.DrainageKm2[hole]:0.#} km² vanishes into (it comes back up at x {grid.AnchorX[spring]:0}, z {grid.AnchorZ[spring]:0})");
                }
            }

            return best;
        }

        /// <summary>
        /// Finds the nearest scarp of a kind whose face stands in the land as built, and takes you to the foot of its
        /// highest part. Scarps are known without building the land; only the land beside the ones looked at is built.
        /// </summary>
        private TextCommandResult GotoScarp(TextCommandCallingArgs args, IServerPlayer player, string kindName, RealisticRivers.Landscape.Scarps.Kind wanted)
        {
            if (planner.Ground is not RealisticRivers.Terrain.OwnLandGround own || own.Land.World.Scarps == null)
            {
                return TextCommandResult.Error("This world's land has no scarps: they need the mod's own terrain on worlds whose river settings were locked from 0.9.48 on.");
            }

            int radius = Math.Clamp((int)args[1], 1, 16) * 1000;
            int groupId = args.Caller.FromChatGroupId;
            BlockPos pos = args.Caller.Pos.AsBlockPos;
            string label = kindName == "faultscarp" ? "fault scarp" : kindName;
            Vec3d target = null;
            planner.RunInBackground(() =>
            {
                const int Tries = 6;
                const int Spots = 6;
                const int LeastDrop = 10;
                RealisticRivers.Landscape.LandscapeWorld world = own.Land.World;
                foreach (RealisticRivers.Landscape.Scarps.Scarp scarp in world.Scarps.Near(pos.X, pos.Z, radius).Where(s => s.Kind == wanted).Take(Tries))
                {
                    int most = 0;
                    for (int k = -Spots; k <= Spots; k++)
                    {
                        double along = 0.7 * scarp.HalfLength * k / Spots;
                        (double footX, double footZ) = world.OnScarp(scarp, along, -scarp.FaceHalf - 12);
                        (double lipX, double lipZ) = world.OnScarp(scarp, along, scarp.FaceHalf + 6);
                        GroundColumn foot = own.At((int)Math.Round(footX), (int)Math.Round(footZ));
                        GroundColumn lip = own.At((int)Math.Round(lipX), (int)Math.Round(lipZ));
                        if (lip.Height - foot.Height > most && !foot.InLake && !foot.SaltWater)
                        {
                            most = lip.Height - foot.Height;
                            target = new Vec3d((int)Math.Round(footX) + 0.5, foot.Height + 2, (int)Math.Round(footZ) + 0.5);
                        }
                    }

                    if (most >= LeastDrop)
                    {
                        double distance = Math.Sqrt((target.X - pos.X) * (target.X - pos.X) + (target.Z - pos.Z) * (target.Z - pos.Z));
                        return $"Teleporting {distance / 1000:0.#} km to the foot of {(wanted == RealisticRivers.Landscape.Scarps.Kind.Escarpment ? "an" : "a")} {label} {2 * scarp.HalfLength / 1000:0.#} km long, its face {most} blocks high here, at x {(int)target.X}, z {(int)target.Z}. If the land there is not generated yet it is made as it loads.";
                    }

                    target = null;
                }

                return $"No {label} found within {radius / 1000} km of you; try a larger radius (up to 16). Fault scarps run along rifts and the feet of ranges, cuestas stand on the flat rock of coastal plains and old continental interiors, and escarpments face the coast from 4.5 to 15 km inland.";
            }, message =>
            {
                Reply(player, groupId, message);
                if (target != null)
                {
                    player.Entity.TeleportTo(target);
                }
            });

            return TextCommandResult.Success($"Looking for {(kindName == "escarpment" ? "an" : "a")} {label} within {radius / 1000} km; this can take a minute.");
        }

        /// <summary>
        /// Finds the nearest dry landform of a kind: on a grid over the dry land (or over closed basins, for playas and
        /// salt lakes), nearest first, then by a close look around each point.
        /// </summary>
        private TextCommandResult GotoArid(TextCommandCallingArgs args, IServerPlayer player, string kindName)
        {
            if (planner.Ground is not RealisticRivers.Terrain.OwnLandGround own || own.Land.Dry == null)
            {
                return TextCommandResult.Error("This world's land has no dry landforms: they need the mod's own terrain on worlds whose river settings were locked from 0.9.42 on, with Arid landforms on.");
            }

            string label = kindName == "saltlake" ? "salt lake" : kindName;
            bool basin = kindName == "playa" || kindName == "saltlake";
            int radius = Math.Clamp((int)args[1], 1, 16) * 1000;
            int groupId = args.Caller.FromChatGroupId;
            BlockPos pos = args.Caller.Pos.AsBlockPos;
            Vec3d target = null;
            planner.RunInBackground(() =>
            {
                RealisticRivers.Terrain.SimulatedLand land = own.Land;
                RealisticRivers.Landscape.LandscapeWorld world = land.World;
                int size = 2 * (radius / GotoStep) + 1;
                int originX = pos.X - size / 2 * GotoStep;
                int originZ = pos.Z - size / 2 * GotoStep;
                own.Prepare(originX, originZ, originX + (size - 1) * GotoStep, originZ + (size - 1) * GotoStep);
                var candidates = new System.Collections.Concurrent.ConcurrentBag<(double Distance, int X, int Z)>();
                System.Threading.Tasks.Parallel.For(0, size, z =>
                {
                    for (int x = 0; x < size; x++)
                    {
                        int bx = originX + x * GotoStep;
                        int bz = originZ + z * GotoStep;
                        bool hit = basin
                            ? world.BasinAt(bx, bz) >= RealisticRivers.Landscape.Basins.Part.Playa
                            : world.Aridity.DrynessAt(bx, bz) >= 0.4;
                        if (hit)
                        {
                            double dx = x - size / 2;
                            double dz = z - size / 2;
                            candidates.Add((dx * dx + dz * dz, bx, bz));
                        }
                    }
                });

                var sorted = candidates.ToList();
                sorted.Sort();
                int checks = 0;
                foreach ((double _, int cx, int cz) in sorted)
                {
                    if (++checks > ShoreChecks)
                    {
                        break;
                    }

                    for (int dz = -2; dz <= 2; dz++)
                    {
                        for (int dx = -2; dx <= 2; dx++)
                        {
                            int sx = cx + dx * 16;
                            int sz = cz + dz * 16;
                            if (!IsArid(own, kindName, sx, sz, out int y))
                            {
                                continue;
                            }

                            target = new Vec3d(sx + 0.5, y + 2, sz + 0.5);
                            double distance = Math.Sqrt((double)(sx - pos.X) * (sx - pos.X) + (double)(sz - pos.Z) * (sz - pos.Z));
                            return $"Teleporting {distance / 1000:0.#} km to a {label} at x {sx}, z {sz}, ground y {y}. If the land there is not generated yet it is made as it loads.";
                        }
                    }
                }

                return $"No {label} found within {radius / 1000} km of you. Dry landforms lie where little rain falls: mesas and buttes where flat rock layers are, dunes on sand seas, playas and salt lakes in closed basins. Try a larger radius (up to 16).";
            }, message =>
            {
                Reply(player, groupId, message);
                if (target != null)
                {
                    player.Entity.TeleportTo(target);
                }
            });

            return TextCommandResult.Success($"Looking for a {label} within {radius / 1000} km; this can take a minute.");
        }

        /// <summary>Names of the eight ways the wind can come from, clockwise from north (the game's -z).</summary>
        private static readonly string[] CompassPoints = { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" };

        private TextCommandResult OnRain(TextCommandCallingArgs args)
        {
            planner.TryStart();
            if (planner.UnavailableReason != null)
            {
                return TextCommandResult.Error("River planner is off: " + planner.UnavailableReason + ".");
            }

            RealisticRivers.Landscape.Rainfall rainfall = planner.Settings.LandRain;
            if (rainfall == null)
            {
                return TextCommandResult.Error(NoLandRain);
            }

            IServerPlayer player = args.Caller.Player as IServerPlayer;
            int groupId = args.Caller.FromChatGroupId;
            BlockPos pos = args.Caller.Pos.AsBlockPos;
            planner.RunInBackground(() =>
            {
                double turn = Math.Atan2(-rainfall.Wind.X, rainfall.Wind.Z) / (2 * Math.PI);
                string from = CompassPoints[((int)Math.Round(8 * turn) + 8) % 8];
                double inland = planner.Settings.PlateOceans.InlandDistanceAt(pos.X, pos.Z);
                string distance = inland >= RealisticRivers.Landscape.Continents.InlandCap ? $"more than {RealisticRivers.Landscape.Continents.InlandCap / 1000:0} km from the sea" : $"about {inland / 1000:0} km from the sea";
                string place = rainfall.IsRainShadow(pos.X, pos.Z) ? ", in the rain shadow of high ground upwind" : rainfall.IsWetCoast(pos.X, pos.Z) ? ", on a wet coast" : string.Empty;
                return $"The region here gets {rainfall.RainAt(pos.X, pos.Z) / 255:0%} of the wettest rain, {distance}{place}. The prevailing wind comes from the {from}.";
            }, message => Reply(player, groupId, message));
            return TextCommandResult.Success("Following the wind; the result follows in chat.");
        }

        private const string NoLandRain = "This world's rain is the game's own: rain follows the land on the mod's own terrain, on worlds whose river settings were locked from 0.9.53 on.";

        /// <summary>Finds the nearest wet coast or rain shadow. Only the spot itself needs its land built, so far places are quick to find.</summary>
        private TextCommandResult GotoRain(TextCommandCallingArgs args, IServerPlayer player, string kindName)
        {
            RealisticRivers.Landscape.Rainfall rainfall = planner.Settings.LandRain;
            if (rainfall == null)
            {
                return TextCommandResult.Error(NoLandRain);
            }

            bool coast = kindName == "wetcoast";
            string label = coast ? "wet coast" : "rain shadow";
            int radius = Math.Clamp((int)args[1], 1, 64) * 1000;
            int groupId = args.Caller.FromChatGroupId;
            BlockPos pos = args.Caller.Pos.AsBlockPos;
            Vec3d target = null;
            planner.RunInBackground(() =>
            {
                IGround ground = planner.Ground;
                int steps = radius / RainStep;
                var spots = new System.Collections.Generic.List<(double Distance, int X, int Z)>();
                for (int dz = -steps; dz <= steps; dz++)
                {
                    for (int dx = -steps; dx <= steps; dx++)
                    {
                        int x = pos.X + dx * RainStep;
                        int z = pos.Z + dz * RainStep;
                        if (x >= 0 && z >= 0 && x < ground.MapSizeX && z < ground.MapSizeZ && (coast ? rainfall.IsWetCoast(x, z) : rainfall.IsRainShadow(x, z)))
                        {
                            spots.Add((Math.Sqrt((double)dx * dx + (double)dz * dz) * RainStep, x, z));
                        }
                    }
                }

                spots.Sort();
                foreach ((double distance, int x, int z) in spots.Take(RainChecks))
                {
                    GroundColumn column = ground.At(x, z);
                    if (column.InLake || column.SaltWater || column.Height < ground.SeaLevel)
                    {
                        continue;
                    }

                    target = new Vec3d(x + 0.5, column.Height + 2, z + 0.5);
                    return $"Teleporting {distance / 1000:0.#} km to a {label} at x {x}, z {z}, ground y {column.Height}, with {rainfall.RainAt(x, z) / 255:0%} of the wettest rain. If the land there is not generated yet it is made as it loads.";
                }

                return $"No {label} found within {radius / 1000} km of you; try a larger radius (up to 64).";
            }, message =>
            {
                Reply(player, groupId, message);
                if (target != null)
                {
                    player.Entity.TeleportTo(target);
                }
            });

            return TextCommandResult.Success($"Looking for a {label} within {radius / 1000} km; this can take a minute.");
        }

        /// <summary>Spacing of the spots <see cref="GotoRain"/> looks at, in blocks.</summary>
        private const int RainStep = 500;

        /// <summary>Most spots <see cref="GotoRain"/> checks for dry ground to stand on, nearest first.</summary>
        private const int RainChecks = 40;

        /// <summary>Whether a column is part of a dry landform of a kind, and the Y to stand on there.</summary>
        private static bool IsArid(RealisticRivers.Terrain.OwnLandGround own, string kindName, int x, int z, out int y)
        {
            RealisticRivers.Terrain.SimulatedLand.Built column = own.Read(x, z);
            y = Math.Max(column.Ground, column.LakeTop);
            if (column.SeaWater || column.Ground < own.SeaLevel)
            {
                return false;
            }

            switch (kindName)
            {
                case "saltlake":
                    return column.SaltLake;
                case "playa":
                    return column.Arid == RealisticRivers.Landscape.DryLand.Form.Playa;
                case "dune":
                    return column.Arid == RealisticRivers.Landscape.DryLand.Form.Dune && column.SandDepth > 6;
                case "mesa":
                case "butte":
                {
                    if (column.Arid != RealisticRivers.Landscape.DryLand.Form.Stepped || column.LakeTop > column.Ground)
                    {
                        return false;
                    }

                    // A flat top standing clear of the land around it: a butte is narrow (the land drops within 64 blocks
                    // on every side), a mesa is broad (it drops on some sides only).
                    int drops = 0;
                    for (int k = 0; k < 8; k++)
                    {
                        double angle = k * Math.PI / 4;
                        int reach = kindName == "butte" ? 48 : 160;
                        int around = own.At(x + (int)(reach * Math.Cos(angle)), z + (int)(reach * Math.Sin(angle))).Height;
                        if (around <= column.Ground - 8)
                        {
                            drops++;
                        }
                    }

                    return kindName == "butte" ? drops == 8 : drops >= 3 && drops < 8;
                }

                case "canyon":
                {
                    // A dry stream's bed with walls at least 20 blocks high close on both sides.
                    (double distance, double area) = own.Land.World.StreamAt(x, z);
                    if (distance > 8 || area < 2 || own.Land.World.Aridity.DrynessAt(x, z) < 0.4)
                    {
                        return false;
                    }

                    int walls = 0;
                    for (int k = 0; k < 4; k++)
                    {
                        double angle = k * Math.PI / 4;
                        (double sx, double sz) = (Math.Cos(angle), Math.Sin(angle));
                        int a = own.At(x + (int)(64 * sx), z + (int)(64 * sz)).Height;
                        int b = own.At(x - (int)(64 * sx), z - (int)(64 * sz)).Height;
                        if (a >= column.Ground + 20 && b >= column.Ground + 20)
                        {
                            walls++;
                        }
                    }

                    return walls > 0;
                }

                default:
                    return false;
            }
        }

        /// <summary>
        /// Finds the nearest river through dry country, where the woodland along it stands out most: plans the 16 km tiles
        /// around you, nearest first, and stands you beside the nearest point that is wide enough and not in a lake.
        /// </summary>
        private TextCommandResult GotoRiverside(TextCommandCallingArgs args, IServerPlayer player)
        {
            RealisticRivers.Landscape.Aridity aridity = (planner.Ground as RealisticRivers.Terrain.OwnLandGround)?.Land.World.Aridity;
            if (aridity == null || !planner.World.RiversideForest || !planner.World.CarveRivers)
            {
                return TextCommandResult.Error("This world has no riverside forest to look for: that needs the mod's own terrain and rivers, on worlds whose river settings were locked from 0.9.56 on. On the game's terrain, use find to get to a river.");
            }

            int radius = Math.Clamp((int)args[1], 1, 16) * 1000;
            int groupId = args.Caller.FromChatGroupId;
            BlockPos pos = args.Caller.Pos.AsBlockPos;
            TileCache tiles = planner.Tiles;
            Vec3d target = null;
            planner.RunInBackground(() =>
            {
                int size = planner.World.TileSize;
                var around = new System.Collections.Generic.List<(double Distance, int X, int Z)>();
                for (int tileZ = tiles.TileXOf(pos.Z - radius); tileZ <= tiles.TileXOf(pos.Z + radius); tileZ++)
                {
                    for (int tileX = tiles.TileXOf(pos.X - radius); tileX <= tiles.TileXOf(pos.X + radius); tileX++)
                    {
                        double dx = Math.Max(0, Math.Max(tileX * (double)size - pos.X, pos.X - (tileX + 1.0) * size));
                        double dz = Math.Max(0, Math.Max(tileZ * (double)size - pos.Z, pos.Z - (tileZ + 1.0) * size));
                        around.Add((Math.Sqrt(dx * dx + dz * dz), tileX, tileZ));
                    }
                }

                around.Sort();
                double best = radius;
                foreach ((double nearest, int tileX, int tileZ) in around)
                {
                    if (nearest >= best)
                    {
                        break;
                    }

                    RiverTile tile = tiles.Get(tileX, tileZ);
                    for (int p = 0; p < tile.PointCount; p++)
                    {
                        double distance = Math.Sqrt((tile.X[p] - pos.X) * (tile.X[p] - pos.X) + (tile.Z[p] - pos.Z) * (tile.Z[p] - pos.Z));
                        if (distance >= best || 2 * tile.HalfWidth[p] < RiversideWidth || tile.InWater(p) || !tile.Contains((int)tile.X[p], (int)tile.Z[p])
                            || aridity.DrynessAt(tile.X[p], tile.Z[p]) < RiversideDryness)
                        {
                            continue;
                        }

                        best = distance;
                        target = new Vec3d((int)tile.X[p] + 0.5, tile.WaterY[p] + 2, (int)tile.Z[p] + 0.5);
                    }
                }

                return target == null
                    ? $"No river through dry country within {radius / 1000} km of you. Try a larger radius (up to 16)."
                    : $"Teleporting {best / 1000:0.#} km to a river through dry country at x {(int)target.X}, z {(int)target.Z}. If the land there is not generated yet it is made as it loads.";
            }, message =>
            {
                Reply(player, groupId, message);
                if (target != null)
                {
                    player.Entity.TeleportTo(target);
                }
            });

            return TextCommandResult.Success($"Looking for a river through dry country within {radius / 1000} km; each 16 km tile takes about ten seconds to plan.");
        }

        private TextCommandResult OnGoto(TextCommandCallingArgs args)
        {
            string kindName = (string)args[0];
            planner.TryStart();
            if (planner.UnavailableReason != null)
            {
                return TextCommandResult.Error("River planner is off: " + planner.UnavailableReason + ".");
            }

            IServerPlayer player = args.Caller.Player as IServerPlayer;
            if (player?.Entity == null)
            {
                return TextCommandResult.Error("Run this in game.");
            }

            if (ShoreKinds.TryGetValue(kindName, out RealisticRivers.Landscape.Shores.Feature shoreKind))
            {
                return GotoShore(args, player, kindName, shoreKind);
            }

            if (kindName == RiversideKind)
            {
                return GotoRiverside(args, player);
            }

            if (kindName == "lake")
            {
                return GotoLake(args, player);
            }

            if (VolcanoKinds.Contains(kindName))
            {
                return GotoVolcano(args, player, kindName);
            }

            if (GlacialKinds.TryGetValue(kindName, out int glacialKind))
            {
                return GotoGlacial(args, player, kindName, glacialKind);
            }

            if (AridKinds.Contains(kindName))
            {
                return GotoArid(args, player, kindName);
            }

            if (ScarpKinds.TryGetValue(kindName, out RealisticRivers.Landscape.Scarps.Kind scarpKind))
            {
                return GotoScarp(args, player, kindName, scarpKind);
            }

            if (RiverFormKinds.TryGetValue(kindName, out RiverFormKind riverForm))
            {
                return GotoRiverForm(args, player, riverForm);
            }

            if (KarstKinds.Contains(kindName))
            {
                return GotoKarst(args, player, kindName);
            }

            if (RainKinds.Contains(kindName))
            {
                return GotoRain(args, player, kindName);
            }

            if (WetlandKinds.TryGetValue(kindName, out RealisticRivers.Landscape.Wetlands.Kind wetlandKind))
            {
                return GotoWetland(args, player, kindName, wetlandKind);
            }

            var kind = (LandformSearch.Kind)Array.IndexOf(LandformSearch.Names, kindName);
            if (kind == LandformSearch.Kind.Fjord && planner.Ground is not RealisticRivers.Terrain.OwnLandGround { Land.World.Glaciers: not null })
            {
                return TextCommandResult.Error("This world's land has no fjords: they are made by the ice-age glaciers of the mod's own terrain, on worlds whose river settings were locked from 0.9.23 on. Try mountain, plateau or valley.");
            }

            int radius = Math.Clamp((int)args[1], 1, 16) * 1000;
            int groupId = args.Caller.FromChatGroupId;
            BlockPos pos = args.Caller.Pos.AsBlockPos;
            Vec3d target = null;
            planner.RunInBackground(() =>
            {
                IGround ground = planner.Ground;
                int size = 2 * (radius / GotoStep) + 1;
                int originX = pos.X - size / 2 * GotoStep;
                int originZ = pos.Z - size / 2 * GotoStep;
                ground.Prepare(originX, originZ, originX + (size - 1) * GotoStep, originZ + (size - 1) * GotoStep);
                var heights = new float[size * size];
                var wet = new bool[size * size];

                // A fjord is the drowned glacial valley itself, not any narrow arm of the open sea.
                RealisticRivers.Landscape.LandscapeWorld land = (ground as RealisticRivers.Terrain.OwnLandGround)?.Land.World;
                bool[] fjordWater = kind == LandformSearch.Kind.Fjord ? new bool[size * size] : null;
                System.Threading.Tasks.Parallel.For(0, size, z =>
                {
                    for (int x = 0; x < size; x++)
                    {
                        int cx = originX + x * GotoStep;
                        int cz = originZ + z * GotoStep;
                        GroundColumn column = ground.At(cx, cz);
                        heights[z * size + x] = column.Height - ground.SeaLevel;
                        wet[z * size + x] = column.SaltWater && column.Height < ground.SeaLevel;
                        if (fjordWater != null && wet[z * size + x])
                        {
                            fjordWater[z * size + x] = land.ShapedWithFjords(cx, cz).Fjord > 0.25;
                        }
                    }
                });

                (int X, int Z)? found = LandformSearch.Nearest(heights, wet, size, planner.Settings.MapSizeY - ground.SeaLevel, kind, fjordWater);
                if (found == null)
                {
                    if (kind == LandformSearch.Kind.Fjord && land?.Glaciers != null)
                    {
                        double temperature = land.Glaciers.SeaLevelTemperatureAt(pos.X, pos.Z);
                        float line = land.Glaciers.IceLineAt(pos.X, pos.Z) * (float)(planner.Settings.MapSizeY / 256.0);
                        string advice = temperature < 8
                            ? $"It is cold enough here ({temperature:0.#} °C at sea level, ice-age snow line about {line:0} blocks above the sea), so look for a coast with mountains rising well above that line: glaciers form on high ground and need room to flow down to the sea. Flat or low coasts get none."
                            : $"Here it is {temperature:0.#} °C at sea level; they are common where it is below about 8 °C, so head towards the poles.";
                        return $"No fjord within {radius / 1000} km of you. Fjords form only where ice-age glaciers reached the sea: cold coasts with mountains. {advice}";
                    }

                    return $"No {kindName} within {radius / 1000} km of you; try a larger radius (up to 16).";
                }

                int bx = originX + found.Value.X * GotoStep;
                int bz = originZ + found.Value.Z * GotoStep;
                string about = string.Empty;
                if (kind == LandformSearch.Kind.Fjord)
                {
                    // The search grid is 64 blocks: the nearest dry grid point can be high up a fjord's wall. Walk from the
                    // water towards it block by block and stand at the first dry column, at the water's edge.
                    int waterX = bx;
                    int waterZ = bz;
                    int depth = ground.SeaLevel - ground.At(waterX, waterZ).Height;
                    (int X, int Z)? dry = LandformSearch.NearestDry(heights, wet, size, found.Value.X, found.Value.Z);
                    if (dry != null)
                    {
                        int dryX = originX + dry.Value.X * GotoStep;
                        int dryZ = originZ + dry.Value.Z * GotoStep;
                        double length = Math.Sqrt((double)(dryX - waterX) * (dryX - waterX) + (double)(dryZ - waterZ) * (dryZ - waterZ));
                        bx = dryX;
                        bz = dryZ;
                        for (int k = 1; k <= (int)length; k++)
                        {
                            int sx = waterX + (int)Math.Round((dryX - waterX) * k / length);
                            int sz = waterZ + (int)Math.Round((dryZ - waterZ) * k / length);
                            GroundColumn column = ground.At(sx, sz);
                            if (column.Height >= ground.SeaLevel && !column.SaltWater)
                            {
                                bx = sx;
                                bz = sz;
                                break;
                            }
                        }

                        string side = Math.Abs(waterX - bx) > Math.Abs(waterZ - bz) ? (waterX > bx ? "east" : "west") : (waterZ > bz ? "south" : "north");
                        about = $" The water is to your {side}, {depth} blocks deep there.";
                    }
                }

                int groundY = ground.At(bx, bz).Height;
                target = new Vec3d(bx + 0.5, groundY + 2, bz + 0.5);
                double distance = Math.Sqrt((double)(bx - pos.X) * (bx - pos.X) + (double)(bz - pos.Z) * (bz - pos.Z));
                return $"Teleporting {distance / 1000:0.#} km to a {kindName}{(kind == LandformSearch.Kind.Valley ? " floor" : kind == LandformSearch.Kind.Mountain ? " summit" : kind == LandformSearch.Kind.Fjord ? " shore" : string.Empty)} at x {bx}, z {bz}, ground y {groundY}. If the land there is not generated yet it is made as it loads.{about}";
            }, message =>
            {
                Reply(player, groupId, message);
                if (target != null)
                {
                    player.Entity.TeleportTo(target);
                }
            });

            return TextCommandResult.Success($"Searching for the nearest {kindName}.");
        }

        /// <summary>Runs a search from the world's spawn in the background, then teleports the calling player to the spot it found.</summary>
        private TextCommandResult TeleportFromSpawn(TextCommandCallingArgs args, string started, System.Func<ShoreFinder, int, int, (ShoreFinder.Spot? Spot, string Message)> search)
        {
            planner.TryStart();
            if (planner.UnavailableReason != null)
            {
                return TextCommandResult.Error("River planner is off: " + planner.UnavailableReason + ".");
            }

            IServerPlayer player = args.Caller.Player as IServerPlayer;
            if (player?.Entity == null)
            {
                return TextCommandResult.Error("Run this in game.");
            }

            int groupId = args.Caller.FromChatGroupId;
            Vintagestory.API.Common.Entities.EntityPos spawn = api.World.DefaultSpawnPosition;
            int x = spawn != null ? (int)spawn.X : planner.Settings.MapSizeX / 2;
            int z = spawn != null ? (int)spawn.Z : planner.Settings.MapSizeZ / 2;
            Vec3d target = null;
            planner.RunInBackground(() =>
            {
                (ShoreFinder.Spot? spot, string message) = search(new ShoreFinder(planner), x, z);
                if (spot != null)
                {
                    target = new Vec3d(spot.Value.X + 0.5, spot.Value.GroundY + 2, spot.Value.Z + 0.5);
                }

                return message;
            }, message =>
            {
                Reply(player, groupId, message);
                if (target != null)
                {
                    player.Entity.TeleportTo(target);
                }
            });

            return TextCommandResult.Success(started);
        }

        private TextCommandResult OnTestRun(TextCommandCallingArgs args)
        {
            planner.TryStart();
            if (planner.UnavailableReason != null)
            {
                return TextCommandResult.Error("River planner is off: " + planner.UnavailableReason + ".");
            }

            IServerPlayer player = args.Caller.Player as IServerPlayer;
            int groupId = args.Caller.FromChatGroupId;
            Vec3d position = args.Caller.Pos;
            int x = position != null ? (int)position.X : planner.Settings.MapSizeX / 2;
            int z = position != null ? (int)position.Z : planner.Settings.MapSizeZ / 2;
            var run = new RiverTestRun(planner, api, (int)args[0], (double)args[1], message =>
            {
                api.Logger.Notification("[realisticrivers] {0}", message);
                Reply(player, groupId, message);
            }, null);
            run.Start(x, z, args[2] as string);
            return TextCommandResult.Success("Test run started; progress goes to the server log" + (player != null ? " and to you." : "."));
        }

        private TextCommandResult OnTerrain(TextCommandCallingArgs args)
        {
            planner.TryStart();
            if (planner.UnavailableReason != null)
            {
                return TextCommandResult.Error("River planner is off: " + planner.UnavailableReason + ".");
            }

            IServerPlayer player = args.Caller.Player as IServerPlayer;
            int groupId = args.Caller.FromChatGroupId;
            Vec3d position = args.Caller.Pos;
            int x = position != null ? (int)position.X : planner.Settings.MapSizeX / 2;
            int z = position != null ? (int)position.Z : planner.Settings.MapSizeZ / 2;
            var run = new TerrainTestRun(planner, api, (int)args[0], message =>
            {
                api.Logger.Notification("[realisticrivers] {0}", message);
                Reply(player, groupId, message);
            }, null);
            run.Start(x, z);
            return TextCommandResult.Success("Terrain test started; the report goes to the server log" + (player != null ? " and to you." : "."));
        }

        private TextCommandResult OnPlants(TextCommandCallingArgs args)
        {
            planner.TryStart();
            if (planner.UnavailableReason != null)
            {
                return TextCommandResult.Error("River planner is off: " + planner.UnavailableReason + ".");
            }

            IServerPlayer player = args.Caller.Player as IServerPlayer;
            int groupId = args.Caller.FromChatGroupId;
            Vec3d position = args.Caller.Pos;
            int x = position != null ? (int)position.X : planner.Settings.MapSizeX / 2;
            int z = position != null ? (int)position.Z : planner.Settings.MapSizeZ / 2;
            var run = new PlantTestRun(planner, api, (int)args[0], message =>
            {
                api.Logger.Notification("[realisticrivers] {0}", message);
                Reply(player, groupId, message);
            }, null);
            run.Start(x, z);
            return TextCommandResult.Success("Plant test started; the report goes to the server log" + (player != null ? " and to you." : "."));
        }

        private TextCommandResult OnWorldMap(TextCommandCallingArgs args)
        {
            string mode = args[1] as string;
            bool generate = string.Equals(mode, "generate", StringComparison.OrdinalIgnoreCase);
            bool explored = string.Equals(mode, "explored", StringComparison.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(mode) && !generate && !explored)
            {
                return TextCommandResult.Error("The second word can only be 'generate' or 'explored'.");
            }

            IServerPlayer player = args.Caller.Player as IServerPlayer;
            int groupId = args.Caller.FromChatGroupId;
            Vec3d position = args.Caller.Pos;
            EntityPos spawn = api.World.DefaultSpawnPosition;
            int x = (int)(position?.X ?? spawn?.X ?? api.World.BlockAccessor.MapSizeX / 2);
            int z = (int)(position?.Z ?? spawn?.Z ?? api.World.BlockAccessor.MapSizeZ / 2);
            var export = new WorldMapExport(api, explored ? 0 : (int)args[0], generate, message =>
            {
                api.Logger.Notification("[realisticrivers] {0}", message);
                Reply(player, groupId, message);
            }, null);
            export.Start(x, z, player?.Entity?.Pos?.XYZ);
            return TextCommandResult.Success("World map started; progress goes to the server log" + (player != null ? " and to you." : "."));
        }

        private TextCommandResult OnDeltas(TextCommandCallingArgs args)
        {
            planner.TryStart();
            if (planner.UnavailableReason != null)
            {
                return TextCommandResult.Error("River planner is off: " + planner.UnavailableReason + ".");
            }

            IServerPlayer player = args.Caller.Player as IServerPlayer;
            int groupId = args.Caller.FromChatGroupId;
            Vec3d position = args.Caller.Pos;
            int x = position != null ? (int)position.X : planner.Settings.MapSizeX / 2;
            int z = position != null ? (int)position.Z : planner.Settings.MapSizeZ / 2;
            var run = new RiverTestRun(planner, api, 1, 0, message =>
            {
                api.Logger.Notification("[realisticrivers] {0}", message);
                Reply(player, groupId, message);
            }, null)
            {
                DeltaSearchTiles = Math.Clamp((int)args[0], 0, 4),
            };
            run.Start(x, z, "deltascan");
            return TextCommandResult.Success("Delta scan started; a tile takes about ten seconds to plan.");
        }

        private TextCommandResult OnProfile(TextCommandCallingArgs args)
        {
            GameplayProfilerSystem profiler = api.ModLoader.GetModSystem<GameplayProfilerSystem>();
            if (profiler == null)
            {
                return TextCommandResult.Error("The gameplay profiler is not loaded.");
            }

            string action = (args[0] as string)?.ToLowerInvariant();
            switch (action)
            {
                case null:
                case "":
                    return TextCommandResult.Success(profiler.Status());
                case "start":
                    return profiler.Start()
                        ? TextCommandResult.Success("The gameplay profiler is recording the server's ticks, chunk generation and every player's render frames. Play as usual, then '/realisticrivers profile stop'.")
                        : TextCommandResult.Success("The gameplay profiler is already recording. " + profiler.Status());
                case "stop":
                    return profiler.Stop(out string path)
                        ? TextCommandResult.Success($"Gameplay profile saved to {path ?? "(could not be written; see the server log)"}. Players' frame reports are saved beside it on their own computers.")
                        : TextCommandResult.Success("The gameplay profiler was not recording.");
                case "save":
                    string saved = profiler.Save();
                    return saved != null
                        ? TextCommandResult.Success($"Gameplay profile so far saved to {saved}; still recording.")
                        : TextCommandResult.Success("The gameplay profiler is not recording, so there is nothing to save.");
                default:
                    return TextCommandResult.Error("Use 'start', 'stop', 'save', or nothing.");
            }
        }

        private TextCommandResult OnTint(TextCommandCallingArgs args)
        {
            planner.TryStart();
            if (planner.Tint == null)
            {
                return TextCommandResult.Error("River water tint is unavailable: " + planner.UnavailableReason + ".");
            }

            string choice = args[0] as string;
            bool on;
            if (string.Equals(choice, "on", StringComparison.OrdinalIgnoreCase))
            {
                on = true;
            }
            else if (string.Equals(choice, "off", StringComparison.OrdinalIgnoreCase))
            {
                on = false;
            }
            else if (string.IsNullOrEmpty(choice))
            {
                on = !planner.Tint.Debug;
            }
            else
            {
                return TextCommandResult.Error("Use 'on', 'off', or nothing to switch.");
            }

            int changed = planner.Tint.Set(on);
            return TextCommandResult.Success(on
                ? $"River water tint is on: {changed} river water blocks in loaded chunks turned light magenta, and newly generated rivers get it too."
                : $"River water tint is off: {changed} river water blocks in loaded chunks went back to plain water, and newly generated rivers are plain.");
        }

        private TextCommandResult OnVanillaWater(TextCommandCallingArgs args)
        {
            planner.TryStart();
            if (planner.Vanilla == null)
            {
                return TextCommandResult.Error("River water conversion is unavailable: " + planner.UnavailableReason + ".");
            }

            string choice = args[0] as string;
            if (string.IsNullOrEmpty(choice))
            {
                return TextCommandResult.Success(planner.Vanilla.On
                    ? "River water is being turned into the game's own water in this world (loaded chunks, chunks as they load, and new rivers)."
                    : "River water is the mod's own in this world. Use 'vanillawater on' before removing the mod.");
            }

            if (string.Equals(choice, "off", StringComparison.OrdinalIgnoreCase))
            {
                planner.Vanilla.Set(false);
                return TextCommandResult.Success("Stopped turning river water into the game's water; water already converted stays as it is, and new rivers get the mod's water again.");
            }

            if (!string.Equals(choice, "on", StringComparison.OrdinalIgnoreCase))
            {
                return TextCommandResult.Error("Use 'on', 'off', or nothing to see the state.");
            }

            int changed = planner.Vanilla.Set(true);
            int radius = Math.Clamp((int)args[1], 0, 64);
            int asked = 0;
            if (radius > 0 && args.Caller.Pos != null)
            {
                BlockPos at = args.Caller.Pos.AsBlockPos;
                asked = planner.Vanilla.LoadAround(at.X / 32, at.Z / 32, radius);
            }

            return TextCommandResult.Success($"River water is now the game's own: {changed} blocks in loaded chunks converted{(asked > 0 ? $", and {asked} chunk columns around you are loading to be converted" : string.Empty)}. Every chunk loaded from now on is converted as it loads, and new rivers use the game's water. Chunks never loaded again keep the mod's water, so visit or load the areas you play in before removing the mod.");
        }

        private static string Direction(double dx, double dz)
        {
            if (Math.Abs(dx) < 1 && Math.Abs(dz) < 1)
            {
                return "away";
            }

            double angle = Math.Atan2(dz, dx) * 180 / Math.PI;
            string[] names = { "east", "south-east", "south", "south-west", "west", "north-west", "north", "north-east" };
            int sector = (int)Math.Round(angle / 45.0);
            return names[((sector % 8) + 8) % 8] + " of you";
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
                int predictedY = planner.ErodedSurface(planner.Ground.At(sample.X, sample.Z).Height, sample.X, sample.Z);
                int error = Math.Abs(predictedY - sample.ActualY);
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
                    worst.PredictedY = predictedY;
                }

                if (sample.ActualRockY >= 0 && sample.ActualRockY <= predictedY)
                {
                    int[] rocks = planner.Rocks.RockColumn(noise, sample.X, sample.Z, predictedY);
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
