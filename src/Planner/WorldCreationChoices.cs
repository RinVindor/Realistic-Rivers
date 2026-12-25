using System;

namespace RealisticRivers.Planner
{
    /// <summary>
    /// What a player picked for this mod on the game's world creation screen (<c>resources/worldconfig.json</c>). Each choice
    /// starts at "as in the mod's settings file", which leaves <see cref="RiversConfig"/> in charge, as does a value this
    /// version does not know.
    /// </summary>
    public static class WorldCreationChoices
    {
        /// <summary>World setting for the land: <c>own</c> or <c>game</c>.</summary>
        public const string Land = "realisticRiversLand";

        /// <summary>World setting for how many rivers there are: <c>none</c>, <c>few</c>, <c>normal</c> or <c>many</c>.</summary>
        public const string Amount = "realisticRiversAmount";

        /// <summary>World setting for how many volcanoes there are, with the same values.</summary>
        public const string Volcanoes = "realisticRiversVolcanoes";

        /// <summary>Least drainage of a stream, in km², with few and many rivers; the normal value is the config's default.</summary>
        private const double FewDrainageKm2 = 2;

        private const double ManyDrainageKm2 = 0.2;

        private const double FewVolcanoes = 0.5;

        private const double ManyVolcanoes = 2;

        /// <summary>Puts the choices into the settings of a new world.</summary>
        /// <param name="choice">The value picked for a world setting, or null where there is none.</param>
        public static void Apply(WorldRiverSettings settings, Func<string, string> choice)
        {
            var defaults = new RiversConfig();
            settings.OwnTerrain = choice(Land) switch
            {
                "own" => true,
                "game" => false,
                _ => settings.OwnTerrain,
            };

            string amount = choice(Amount);
            settings.CarveRivers = amount switch
            {
                "none" => false,
                "few" or "normal" or "many" => true,
                _ => settings.CarveRivers,
            };
            settings.MinDrainageKm2 = amount switch
            {
                "few" => FewDrainageKm2,
                "normal" => defaults.RiverMinDrainageKm2,
                "many" => ManyDrainageKm2,
                _ => settings.MinDrainageKm2,
            };

            settings.VolcanoAmount = choice(Volcanoes) switch
            {
                "none" => 0,
                "few" => FewVolcanoes,
                "normal" => defaults.VolcanoAmount,
                "many" => ManyVolcanoes,
                _ => settings.VolcanoAmount,
            };
        }
    }
}
