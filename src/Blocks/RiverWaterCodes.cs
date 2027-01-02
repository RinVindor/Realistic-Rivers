using System;
using System.Globalization;
using Vintagestory.API.Common;

namespace RealisticRivers.Blocks
{
    /// <summary>
    /// Names of the mod's river water blocks, defined once. The family is
    /// <c>realisticrivers:riverwater-{tint}-{speed}-{flow}-{height}</c>: tint is plain or debug (a light magenta tint
    /// for testing), speed is calm or rapid, flow is one of vanilla's water flow codes (eight compass points, d for
    /// falling, still) or an angle between them in 15 degree steps, and height is the liquid level 1 to 7. Vanilla's
    /// liquid spreading builds codes by swapping the last two parts, so flow and height stay last.
    /// </summary>
    public static class RiverWaterCodes
    {
        public const string Family = "riverwater";

        /// <summary>Block class name of the flowing river water, as used in the block type's classByType.</summary>
        public const string BlockClass = "RealisticRivers.RiverWater";

        /// <summary>Block class name of the falling river water.</summary>
        public const string FallClass = "RealisticRivers.RiverFall";

        public const string TintGroup = "tint";
        public const string SpeedGroup = "speed";
        public const string FlowGroup = "flow";
        public const string PlainTint = "plain";
        public const string DebugTint = "debug";
        public const string CalmSpeed = "calm";
        public const string RapidSpeed = "rapid";
        public const string StillFlow = "still";

        /// <summary>Attribute with the push of a full-strength current, in blocks per tick (vanilla's own water values).</summary>
        public const string PushAttribute = "riverPush";

        /// <summary>Angle step between the river water's flow directions, in degrees.</summary>
        public const int StepDegrees = 15;

        /// <summary>Number of flow directions round the compass.</summary>
        public const int Directions = 360 / StepDegrees;

        /// <summary>Prefix of the flow codes for directions between vanilla's eight, followed by the angle in degrees.</summary>
        private const char AnglePrefix = 'a';

        /// <summary>Vanilla's eight flow codes, clockwise from north (-Z) in 45 degree steps.</summary>
        private static readonly string[] Compass = { "n", "ne", "e", "se", "s", "sw", "w", "nw" };

        /// <summary>The flow code of a direction, as a number of steps clockwise from north (0 to 23).</summary>
        public static string FlowCode(int step)
        {
            int degrees = (((step % Directions) + Directions) % Directions) * StepDegrees;
            return degrees % 45 == 0 ? Compass[degrees / 45] : AnglePrefix + degrees.ToString("000", CultureInfo.InvariantCulture);
        }

        /// <summary>The direction of a flow code in degrees clockwise from north, or null for falling, still or unknown.</summary>
        public static double? Degrees(string flow)
        {
            if (string.IsNullOrEmpty(flow))
            {
                return null;
            }

            int compass = Array.IndexOf(Compass, flow);
            if (compass >= 0)
            {
                return compass * 45;
            }

            if (flow[0] == AnglePrefix && int.TryParse(flow.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int degrees))
            {
                return degrees;
            }

            return null;
        }

        /// <summary>The full-height block of the family with the given tint, speed and flow.</summary>
        public static AssetLocation Code(bool debugTint, bool rapid, string flow)
        {
            return new AssetLocation(RealisticRiversSystem.ModId, string.Join("-", Family, debugTint ? DebugTint : PlainTint, rapid ? RapidSpeed : CalmSpeed, flow, "7"));
        }

        /// <summary>
        /// The game's own water block that stands in for a river water block (still water of the same height, or
        /// falling water for falling river water), or null if the block is not river water.
        /// </summary>
        public static AssetLocation VanillaCode(Block block)
        {
            if (block?.Code == null || block.Code.Domain != RealisticRiversSystem.ModId || block.FirstCodePart() != Family)
            {
                return null;
            }

            string[] parts = block.Code.Path.Split('-');
            string height = parts[parts.Length - 1];
            string flow = parts.Length >= 2 ? parts[parts.Length - 2] : StillFlow;
            return new AssetLocation("game", $"water-{(flow == "d" ? "d" : StillFlow)}-{height}");
        }

        /// <summary>The same block with the other tint, or null if the block is not river water.</summary>
        public static AssetLocation WithTint(Block block, bool debugTint)
        {
            if (block?.Code == null || block.Code.Domain != RealisticRiversSystem.ModId || block.FirstCodePart() != Family)
            {
                return null;
            }

            return block.CodeWithVariant(TintGroup, debugTint ? DebugTint : PlainTint);
        }
    }
}
