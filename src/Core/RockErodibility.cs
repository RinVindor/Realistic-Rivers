using System;
using System.Collections.Generic;

namespace RealisticRivers.Core
{
    /// <summary>
    /// How easily a river cuts each vanilla rock, relative to granite. Vanilla gives every rock the same resistance,
    /// so the mod keeps its own table.
    /// </summary>
    /// <remarks>
    /// Source: the ranking follows Sklar and Dietrich (2001), "Sediment and rock strength controls on river incision
    /// into bedrock", Geology 29(12), 1087-1090: erodibility falls with the square of rock tensile strength. The
    /// values are rounded relative figures for game use, not measurements.
    /// </remarks>
    public static class RockErodibility
    {
        /// <summary>Value for rocks not in the table (for example rocks added by other mods).</summary>
        public const float Unknown = 3f;

        private static readonly Dictionary<string, float> ByRock = new Dictionary<string, float>(StringComparer.Ordinal)
        {
            ["chalk"] = 10f,
            ["claystone"] = 10f,
            ["shale"] = 10f,
            ["sandstone"] = 6f,
            ["conglomerate"] = 6f,
            ["limestone"] = 5f,
            ["tuff"] = 5f,
            ["bauxite"] = 3f,
            ["slate"] = 3f,
            ["phyllite"] = 3f,
            ["basalt"] = 2f,
            ["andesite"] = 2f,
            ["kimberlite"] = 1.3f,
            ["peridotite"] = 1.3f,
            ["granite"] = 1f,
            ["chert"] = 0.8f,
        };

        /// <summary>Relative erodibility of a rock block code path such as "rock-granite" or a bare name.</summary>
        public static float For(string rockCode)
        {
            if (string.IsNullOrEmpty(rockCode))
            {
                return Unknown;
            }

            int dash = rockCode.IndexOf('-');
            string name = dash >= 0 ? rockCode.Substring(dash + 1) : rockCode;
            return ByRock.TryGetValue(name, out float value) ? value : Unknown;
        }
    }
}
