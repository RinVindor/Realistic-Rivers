using System;
using System.Linq;
using System.Text;
using RealisticRivers.Landscape;
using RealisticRivers.Terrain;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RealisticRivers.Commands
{
    /// <content>The gravel, soil and clay rivers left, and frozen ground.</content>
    public sealed partial class RiversCommands
    {
        private const string NoRiverSoils = "This world's rivers left no gravel, soil or clay: that needs the mod's own terrain with sediment, on worlds whose river settings were locked from 0.9.80 on.";

        private const string NoPermafrost = "This world has no permafrost: that needs the mod's own terrain with rivers in valleys, on worlds whose river settings were locked from 0.9.80 on.";

        /// <summary>Lists the clays that floodplains can hold in this world, and which of them occur here.</summary>
        private TextCommandResult OnClays(TextCommandCallingArgs args)
        {
            planner.TryStart();
            FloodplainClays clays = api.ModLoader.GetModSystem<GroundLayerSystem>()?.Clays;
            if (clays == null)
            {
                return TextCommandResult.Error(NoRiverSoils);
            }

            BlockPos pos = args.Caller.Pos?.AsBlockPos ?? api.World.DefaultSpawnPosition.AsBlockPos;
            var here = clays.At(pos.X, pos.Z);
            double total = here.Sum(clay => clay.Weight);
            var report = new StringBuilder();
            report.AppendLine($"Clays that floodplains can hold, from every deposit of the game and its mods that puts clay in ordinary soil, with their shares of the clay beds at x {pos.X}, z {pos.Z}:");

            // A clay with several deposits, as the game's red clay has for warm and cold country, is one line.
            foreach (var clay in clays.Found.GroupBy(c => c.Buried))
            {
                double weight = clay.Where(here.Contains).Sum(c => c.Weight);
                string share = weight > 0 ? $"{100 * weight / total:0} %" : "not here (climate or height)";
                report.AppendLine($"- {clay.Key.GetPlacedBlockName(api.World, pos)} ({clay.Key.Code}): {share}");
            }

            return TextCommandResult.Success(report.ToString().TrimEnd());
        }

        /// <summary>What rivers and frost made of the ground at a place, for the <c>here</c> report.</summary>
        private static void DescribeLayers(StringBuilder report, OwnLandGround own, int x, int z)
        {
            SimulatedLand.Layers layers = own.LayersAt(x, z);
            if (own.Land.Alluvium != null)
            {
                Alluvium.Column river = layers.River;
                string clay = river.Clay.Thickness > 0 ? $", with a bed of clay {river.Clay.Thickness} blocks thick {river.Clay.Depth} blocks down" : string.Empty;
                string gravel = $"{river.Soil} blocks of soil over {river.Gravel} of gravel";
                report.AppendLine(river.Kind switch
                {
                    Alluvium.Kind.Fan => $"River-laid ground: a fan, {gravel}.",
                    Alluvium.Kind.Floodplain => $"River-laid ground: a floodplain, {gravel}{clay}.",
                    Alluvium.Kind.Plain => $"River-laid ground: an old plain, {gravel}.",
                    _ => "River-laid ground: none here.",
                });
            }

            if (own.Land.FrozenGround != null)
            {
                FrozenGround.Column frost = layers.Frost;
                string pingo = frost.Pingo ? ", on a pingo" : string.Empty;
                report.AppendLine(frost.Frozen > 0 ? $"Permafrost: {frost.Frozen} blocks, from {frost.Thaw} down{pingo}." : "Permafrost: none here.");
            }
        }

        /// <summary>Takes you to the nearest fan, floodplain, clay bed, frozen ground or pingo. Only the land looked at is built.</summary>
        private TextCommandResult GotoGround(TextCommandCallingArgs args, IServerPlayer player, string kindName)
        {
            bool frozen = kindName is "permafrost" or "pingo";
            var own = planner.Ground as OwnLandGround;
            if (frozen ? own?.Land.FrozenGround == null : own?.Land.Alluvium == null)
            {
                return TextCommandResult.Error(frozen ? NoPermafrost : NoRiverSoils);
            }

            string label = kindName == "claybed" ? "clay bed" : kindName == "permafrost" ? "stretch of permafrost" : kindName;
            FloodplainClays clays = kindName == "claybed" ? api.ModLoader.GetModSystem<GroundLayerSystem>()?.Clays : null;
            int radius = Math.Clamp((int)args[1], 1, 16) * 1000;
            int groupId = args.Caller.FromChatGroupId;
            BlockPos pos = args.Caller.Pos.AsBlockPos;
            Vec3d target = null;
            planner.RunInBackground(() =>
            {
                (int X, int Z)? found = null;
                if (kindName == "pingo")
                {
                    FrozenGround.Pingo pingo = own.Land.FrozenGround.NearestPingo(pos.X, pos.Z, radius);
                    found = pingo == null ? null : ((int)pingo.X, (int)pingo.Z);
                }
                else
                {
                    found = NearestColumn(pos, radius, (x, z) =>
                    {
                        if (!own.Land.MayHoldLayers(x, z, 1))
                        {
                            return false;
                        }

                        SimulatedLand.Layers layers = own.LayersAt(x, z);
                        return kindName switch
                        {
                            "fan" => layers.River.Kind == Alluvium.Kind.Fan,
                            "floodplain" => layers.River.Kind == Alluvium.Kind.Floodplain,
                            "claybed" => layers.River.Clay.Thickness > 0 && clays?.For(layers.River.Clay) != null,
                            _ => layers.Frost.Frozen > 0,
                        };
                    });
                }

                if (found == null)
                {
                    string where = kindName switch
                    {
                        "fan" => "Fans lie where streams leave the foot of a range for flat land",
                        "pingo" => $"Pingos stand on low, moist ground where the mean temperature is below {FrozenGround.PingoTemperature:0} °C",
                        "permafrost" => "Ground stays frozen where the mean temperature is below about -1 °C",
                        _ => "Floodplains lie on the flat floors of river valleys",
                    };
                    return $"No {label} found within {radius / 1000} km of you; try a larger radius (up to 16). {where}.";
                }

                (int atX, int atZ) = found.Value;
                int top = Math.Max(own.ShoreHeight(atX, atZ), own.SeaLevel - 1);
                target = new Vec3d(atX + 0.5, top + 2, atZ + 0.5);
                double distance = Math.Sqrt((double)(atX - pos.X) * (atX - pos.X) + (double)(atZ - pos.Z) * (atZ - pos.Z));
                return $"Teleporting {distance / 1000:0.#} km to a {label} at x {atX}, z {atZ}, ground y {top}. If the land there is not generated yet it is made as it loads.";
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

        /// <summary>The first column that fits on a grid around a position, ring by ring, or null.</summary>
        private static (int X, int Z)? NearestColumn(BlockPos pos, int radius, System.Func<int, int, bool> fits)
        {
            const int step = 32;
            for (int ring = 0; ring <= radius / step; ring++)
            {
                for (int dz = -ring; dz <= ring; dz++)
                {
                    for (int dx = -ring; dx <= ring; dx += Math.Abs(dz) == ring ? 1 : Math.Max(1, 2 * ring))
                    {
                        if (fits(pos.X + dx * step, pos.Z + dz * step))
                        {
                            return (pos.X + dx * step, pos.Z + dz * step);
                        }
                    }
                }
            }

            return null;
        }
    }
}
