using System;
using System.Linq;
using RealisticRivers.Planner;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RealisticRivers.Commands
{
    /// <content>Finding landforms of dry land and coasts, and the rain on them.</content>
    public sealed partial class RiversCommands
    {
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
    }
}
