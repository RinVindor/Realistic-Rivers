namespace RealisticRivers.Terrain
{
    /// <summary>
    /// How much snow an hour of weather adds or melts, by the game's own rule for one spot. The game works it out only at
    /// sea level and at the top of the world and blends the two in a straight line, so where the coast thaws and the top
    /// freezes, its snow line lies at a share of the world's height, whatever the temperature there is.
    /// </summary>
    public static class SnowByHeight
    {
        /// <summary>Above this temperature snow melts, in °C. All figures here are those of WeatherSimulationRegion.UpdateSnowAccumulation.</summary>
        private const float MeltsAbove = 1.5f;

        /// <summary>With less rain than this, snow melts as soon as it is above freezing.</summary>
        private const float DryBelow = 0.05f;

        /// <summary>Degrees above freezing that melt one layer in an hour.</summary>
        private const float DegreesPerLayer = 15;

        /// <summary>Hours of the heaviest rain that build up one layer.</summary>
        private const float HoursPerLayer = 3;

        /// <summary>Snow layers an hour adds (above 0) or melts (below 0).</summary>
        /// <param name="temperature">The temperature there, in °C.</param>
        /// <param name="rain">How hard it rains or snows there, 0 to 1.</param>
        public static float Fallen(float temperature, float rain)
        {
            bool melts = temperature > MeltsAbove || (rain < DryBelow && temperature > 0);
            return melts ? -temperature / DegreesPerLayer : rain / HoursPerLayer;
        }
    }
}
