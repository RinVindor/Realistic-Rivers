using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RealisticRivers.Landscape;
using RealisticRivers.Planner;
using RealisticRivers.Terrain;
using RealisticRivers.Vanilla;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RealisticRivers.Commands
{
    /// <content>The rock the plates lay and the ores that go with it.</content>
    public sealed partial class RiversCommands
    {
        private const string NoPlateRock = "This world keeps the game's rock layers and ores: rock from the plates needs the mod's own terrain on worlds whose river settings were locked from 0.9.70 on.";

        /// <summary>Share of a kind of geology from which a place counts as it.</summary>
        private const double RockKindShare = 0.55;

        /// <summary>Most places <c>goto</c> looks at for dry ground before giving up.</summary>
        private const int RockKindChecks = 200;

        private RockLayers PlateRock => (planner.Ground as OwnLandGround)?.Land.RockLayers;

        /// <summary>Block id of the rock the world should have at every y up to its ground: the game's strata, and the plates' rock over them where the world has it.</summary>
        private int[] PredictedRocks(WorldgenNoiseSet noise, int x, int z, int groundY)
        {
            int[] rocks = planner.Rocks.RockColumn(noise, x, z, groundY);
            api.ModLoader.GetModSystem<PlateRockSystem>()?.Turn(x, z, rocks, groundY);
            return rocks;
        }

        private TextCommandResult OnRocks(TextCommandCallingArgs args)
        {
            planner.TryStart();
            RockLayers layers = PlateRock;
            if (layers == null)
            {
                return TextCommandResult.Error(NoPlateRock);
            }

            BlockPos pos = args.Caller.Pos?.AsBlockPos ?? api.World.DefaultSpawnPosition.AsBlockPos;
            RockLayers.Geology geology = layers.GeologyAt(pos.X, pos.Z);
            var report = new StringBuilder();
            report.AppendLine($"Geology at x {pos.X}, z {pos.Z}: {Describe(geology)}.");

            int ground = api.World.BlockAccessor.GetTerrainMapheightAt(pos);
            if (ground > 0)
            {
                var rocks = new RockLayers.Rock[ground + 1];
                layers.Fill(layers.SquareAt(pos.X, pos.Z), pos.X, pos.Z, api.World.SeaLevel, rocks);
                report.Append("From the ground down:");
                int top = ground;
                for (int y = ground; y >= 1; y--)
                {
                    if (y == 1 || rocks[y - 1] != rocks[y])
                    {
                        report.Append($" {rocks[y].ToString().ToLowerInvariant()} (y {top} to {y});");
                        top = y - 1;
                    }
                }

                report.AppendLine(" caves, ores, volcanoes, stepped rock and limestone country aside.");
            }

            List<(string Ore, double Factor)> ores = OreGround.Ores.Select(ore => (ore, OreGround.FactorAt(ore, geology))).OrderByDescending(o => o.Item2).ToList();
            report.AppendLine($"Commoner here than in the game: {List(ores.Where(o => o.Factor >= 1.25))}.");
            report.Append($"Rarer here: {List(ores.Where(o => o.Factor <= 0.75).Reverse())}.");
            return TextCommandResult.Success(report.ToString());
        }

        private static string List(IEnumerable<(string Ore, double Factor)> ores)
        {
            string list = string.Join(", ", ores.Select(o => $"{o.Ore} x{o.Factor:0.0}"));
            return list.Length == 0 ? "nothing" : list;
        }

        /// <summary>The settings that make up a place, the strongest first.</summary>
        private static string Describe(RockLayers.Geology g)
        {
            var parts = new List<(double Share, string Name)>
            {
                (g.Core, "core of a mountain range"),
                (g.Flank, "folded belt beside a range"),
                (g.Rift, "rift basin"),
                (g.Oceanic, "oceanic crust"),
                (g.Craton * g.Shield, "old shield"),
                (g.Craton * (1 - g.Shield) + g.Plain, "old continent under flat beds"),
                (g.Coastal, "coastal plain or shelf"),
                (g.Arc, "volcanic arc"),
                (Math.Max(g.Plume, g.RiftVolcanism), "volcanic country"),
                (g.Pluton, "granite pluton"),
            };
            return string.Join(", ", parts.Where(p => p.Share >= 0.1).OrderByDescending(p => p.Share).Select(p => $"{p.Name} {100 * Math.Min(1, p.Share):0}%"));
        }

        /// <summary>Finds the nearest dry ground of a kind of geology, on the grid the other searches use.</summary>
        private TextCommandResult GotoRock(TextCommandCallingArgs args, IServerPlayer player, string kindName)
        {
            if (planner.Ground is not OwnLandGround own || own.Land.RockLayers == null)
            {
                return TextCommandResult.Error(NoPlateRock);
            }

            (string label, System.Func<RockLayers.Geology, double> share) = RockKinds[kindName];
            int radius = Math.Clamp((int)args[1], 1, 16) * 1000;
            int groupId = args.Caller.FromChatGroupId;
            BlockPos pos = args.Caller.Pos.AsBlockPos;
            Vec3d target = null;
            planner.RunInBackground(() =>
            {
                int reach = radius / GotoStep;
                var places = new List<(double Distance, int X, int Z)>();
                for (int dz = -reach; dz <= reach; dz++)
                {
                    for (int dx = -reach; dx <= reach; dx++)
                    {
                        double distance = GotoStep * Math.Sqrt((double)dx * dx + (double)dz * dz);
                        int x = pos.X + dx * GotoStep;
                        int z = pos.Z + dz * GotoStep;
                        if (distance <= radius && share(own.Land.RockLayers.GeologyAt(x, z)) >= RockKindShare)
                        {
                            places.Add((distance, x, z));
                        }
                    }
                }

                places.Sort();
                foreach ((double distance, int x, int z) in places.Take(RockKindChecks))
                {
                    GroundColumn ground = own.At(x, z);
                    if (!ground.SaltWater && !ground.InLake)
                    {
                        target = new Vec3d(x + 0.5, ground.Height + 2, z + 0.5);
                        return $"Teleporting {distance / 1000:0.#} km to the nearest {label}, at x {x}, z {z}, ground y {ground.Height}. If the land there is not generated yet it is made as it loads. '/{RootCommand} rocks' tells what lies under you.";
                    }
                }

                return $"No {label} on dry land within {radius / 1000} km of you; try a larger radius (up to 16).";
            }, message =>
            {
                Reply(player, groupId, message);
                if (target != null)
                {
                    player.Entity.TeleportTo(target);
                }
            });

            return TextCommandResult.Success($"Searching for the nearest {label}.");
        }
    }
}
