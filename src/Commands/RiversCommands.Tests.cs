using System;
using System.Collections.Generic;
using System.Text;
using RealisticRivers.Profiling;
using RealisticRivers.Testing;
using RealisticRivers.Vanilla;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RealisticRivers.Commands
{
    /// <content>Commands that measure and check generated land, for testing.</content>
    public sealed partial class RiversCommands
    {
        private const int VerifyStep = 8;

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
