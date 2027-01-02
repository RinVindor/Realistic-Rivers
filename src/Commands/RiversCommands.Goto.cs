using System;
using System.Collections.Generic;
using System.Linq;
using RealisticRivers.Core;
using RealisticRivers.Planner;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RealisticRivers.Commands
{
    /// <content>The kinds of place <c>goto</c> knows, and the command itself.</content>
    public sealed partial class RiversCommands
    {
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

        /// <summary>Kinds of geology <c>goto</c> finds, by the name typed, with what they are called and how much of each a place has.</summary>
        private static readonly Dictionary<string, (string Label, System.Func<RealisticRivers.Landscape.RockLayers.Geology, double> Share)> RockKinds = new Dictionary<string, (string Label, System.Func<RealisticRivers.Landscape.RockLayers.Geology, double> Share)>
        {
            ["rangecore"] = ("core of a mountain range", g => g.Core),
            ["foldbelt"] = ("folded belt", g => g.Flank),
            ["riftbasin"] = ("rift basin", g => g.Rift),
            ["shield"] = ("bare shield", g => g.Craton * g.Shield),
            ["volcanicarc"] = ("volcanic arc", g => g.Arc * 1.5),
        };

        /// <summary>Kinds of place <c>goto</c> takes you to (declared after the shore kinds it lists, which must exist first).</summary>
        private static readonly string[] GroundKinds = { "fan", "floodplain", "claybed", "permafrost", "pingo" };

        private static readonly string[] GotoKinds = LandformSearch.Names.Concat(ShoreKinds.Keys).Append("lake").Concat(VolcanoKinds).Concat(GlacialKinds.Keys).Concat(AridKinds).Concat(ScarpKinds.Keys).Concat(KarstKinds).Concat(RainKinds).Concat(RiverFormKinds.Keys).Concat(WetlandKinds.Keys).Concat(RockKinds.Keys).Concat(GroundKinds).Append(RiversideKind).Append(OceanKind).ToArray();

        /// <summary>The <c>goto</c> name of the edge of the sea.</summary>
        private const string OceanKind = "ocean";

        /// <summary>How far <c>goto ocean</c> looks, in km, when no radius is given: the search is quick and the sea can be far.</summary>
        private const int OceanKm = 200;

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

        /// <summary>Takes the player to dry land at the edge of the sea nearest to them, on either kind of land.</summary>
        private TextCommandResult GotoOcean(TextCommandCallingArgs args)
        {
            int maxKm = args.Parsers[1].IsMissing ? OceanKm : Math.Clamp((int)args[1], 1, 1000);
            BlockPos pos = args.Caller.Pos.AsBlockPos;
            return TeleportFrom(args, pos.X, pos.Z, "Searching for the nearest ocean.", (finder, x, z) =>
            {
                ShoreFinder.Spot? spot = finder.NearestCoast(x, z, maxKm * 1000);
                return spot == null
                    ? (null, $"No ocean within {maxKm} km of you.")
                    : (spot, $"Teleporting {spot.Value.Distance / 1000:0.#} km to the edge of the ocean, at x {spot.Value.X}, z {spot.Value.Z}. If the land there is not generated yet it is made as it loads.");
            });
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

            if (kindName == OceanKind)
            {
                return GotoOcean(args);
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

            if (GroundKinds.Contains(kindName))
            {
                return GotoGround(args, player, kindName);
            }

            if (RockKinds.ContainsKey(kindName))
            {
                return GotoRock(args, player, kindName);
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
    }
}
