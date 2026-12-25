using System;
using RealisticRivers.Gen;
using RealisticRivers.Planner;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RealisticRivers.Commands
{
    /// <content>Finding lakes, wetlands, limestone country and river landforms.</content>
    public sealed partial class RiversCommands
    {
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
    }
}
