using System;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// How the simulated land's heights are stretched before they are fitted to the world: low ground keeps about its
    /// height and higher ground is raised more and more, so plains stay plains while hills and ranges stand tall. The
    /// simulation balances rising against wearing at heights of a few tens of blocks: rising faster would lift the
    /// lowlands just as much, while this keeps the coasts and valley floors where they were. Below sea level nothing is
    /// stretched.
    /// </summary>
    /// <remarks>
    /// Game worlds squeeze distances far more than heights would allow at real proportions: a mountain belt here is a
    /// few kilometres wide where a real one is a hundred or more, so at the same slope it would be a few dozen blocks
    /// high. Games (and the game's own terrain) exaggerate height for that reason. The stretch is tuned on offline
    /// height counts over 80 km of land, not taken from a source.
    /// </remarks>
    public static class Relief
    {
        /// <summary>Height above sea level, in simulated blocks, at which ground is stretched to twice its height.</summary>
        public const double DoublingHeight = 25;

        /// <summary>Stretched height of a simulated height above sea level, both in simulated blocks.</summary>
        public static double Stretch(double height)
        {
            return height <= 0 ? height : height * (1 + height / DoublingHeight);
        }

        /// <summary>The simulated height that <see cref="Stretch"/> raises to the given height.</summary>
        public static double Unstretch(double stretched)
        {
            if (stretched <= 0)
            {
                return stretched;
            }

            double h = DoublingHeight;
            return (Math.Sqrt(h * h + 4 * h * stretched) - h) / 2;
        }

        /// <summary>Blocks kept free between the highest peak and the top of the world.</summary>
        public const int Headroom = 16;

        /// <summary>Share of the room above sea level that land keeps its simulated height in; higher land is eased down to fit.</summary>
        private const double KneeShare = 0.6;

        /// <summary>The same where peaks keep their shapes: easing starts lower, which leaves them room to differ in height.</summary>
        private const double KeenKneeShare = 0.4;

        /// <summary>
        /// Simulated height above sea level to world blocks above sea level: stretched on worlds with taller land, scaled
        /// to the world's height, peaks eased under the top.
        /// </summary>
        /// <param name="height">Simulated height above sea level.</param>
        /// <param name="tallLand">Whether higher ground is stretched (see <see cref="Stretch"/>).</param>
        /// <param name="mapSizeY">The world's height in blocks.</param>
        /// <param name="seaLevel">The world's sea level in blocks.</param>
        /// <param name="keenPeaks">
        /// With <paramref name="tallLand"/>, high ground is eased by its simulated height instead of its stretched one.
        /// The stretch grows with the square of the height, so easing it afterwards pressed everything above about 45
        /// simulated blocks against the top of the world, as flat table land; this way ridges, peaks and the valleys
        /// between them keep their shapes. False gives the land of worlds made before 0.9.66.
        /// </param>
        public static double Fit(double height, bool tallLand, int mapSizeY, int seaLevel, bool keenPeaks = false)
        {
            double scale = mapSizeY / 256.0;
            double room = mapSizeY - Headroom - seaLevel;
            if (tallLand && keenPeaks)
            {
                double easedFrom = KeenKneeShare * room;
                double start = Unstretch(easedFrom / scale);
                if (height > start)
                {
                    // Carries on at the stretch's own steepness there, then ever more gently towards the top.
                    double steepness = scale * (1 + 2 * start / DoublingHeight);
                    double rest = room - easedFrom;
                    return easedFrom + rest * (1 - Math.Exp(-steepness * (height - start) / rest));
                }
            }

            double h = (tallLand ? Stretch(height) : height) * scale;
            double knee = KneeShare * room;
            return h <= knee ? h : knee + (room - knee) * Math.Tanh((h - knee) / (room - knee));
        }
    }
}
