using System;
using Newtonsoft.Json.Linq;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// The game's rules for ground cover and trees give heights as a share of the world's height, counted from its bottom,
    /// and mean them for its own sea at 43% of it: soil ends and glaciers begin a little above half. With a lower sea the
    /// same share lies much higher above the sea, so each is moved to lie at the same share of the room above the sea
    /// (or of the depth below it) as the game has it.
    /// </summary>
    public static class HeightShares
    {
        /// <summary>A share of the world's height, moved with the sea.</summary>
        /// <param name="share">The share the game gives, 0 at the bottom of the world and 1 at its top.</param>
        /// <param name="gameSea">The game's sea level, as a share.</param>
        /// <param name="sea">The world's sea level, as a share.</param>
        public static double Moved(double share, double gameSea, double sea)
        {
            if (share >= 1)
            {
                return share;
            }

            return share < gameSea
                ? share * sea / gameSea
                : sea + (share - gameSea) * (1 - sea) / (1 - gameSea);
        }

        /// <summary>Moves every number under the given names, anywhere in a file's contents, and returns how many there were.</summary>
        public static int Move(JToken file, double gameSea, double sea, params string[] names)
        {
            int moved = 0;
            if (file is not JContainer container)
            {
                return moved;
            }

            foreach (JToken token in container.DescendantsAndSelf())
            {
                if (token is JProperty property && property.Value is JValue { Type: JTokenType.Integer or JTokenType.Float } value
                    && Array.Exists(names, name => name.Equals(property.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    value.Value = Moved(value.ToObject<double>(), gameSea, sea);
                    moved++;
                }
            }

            return moved;
        }
    }
}
