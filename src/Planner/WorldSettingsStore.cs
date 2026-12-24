using System;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RealisticRivers.Planner
{
    /// <summary>
    /// Reads and writes a world's locked river settings in its save. Land already generated was made with them, so they
    /// are never replaced by guesswork: a second copy is kept in case the first cannot be read, and settings written by a
    /// newer version of the mod are recognised rather than read as if this version knew them.
    /// </summary>
    public sealed class WorldSettingsStore
    {
        /// <summary>Savegame data key of the second copy.</summary>
        public const string BackupKey = WorldRiverSettings.SaveKey + ":backup";

        /// <summary>Savegame data key where stored settings that could not be read are kept when the owner opens the world anyway.</summary>
        public const string UnreadableKey = WorldRiverSettings.SaveKey + ":unreadable";

        private readonly Func<string, byte[]> read;
        private readonly Action<string, byte[]> write;

        /// <param name="read">Gives the save's data under a key, or null.</param>
        /// <param name="write">Stores data in the save under a key.</param>
        public WorldSettingsStore(Func<string, byte[]> read, Action<string, byte[]> write)
        {
            this.read = read;
            this.write = write;
        }

        /// <summary>What a save holds.</summary>
        public enum State
        {
            /// <summary>No settings: the mod has not run in this world.</summary>
            None,

            /// <summary>Settings this version of the mod understands.</summary>
            Readable,

            /// <summary>Settings written by a newer version of the mod.</summary>
            Newer,

            /// <summary>Settings are stored, but neither copy can be read.</summary>
            Unreadable,
        }

        /// <summary>
        /// The stored settings as they are, not yet migrated; null for <see cref="State.None"/> and
        /// <see cref="State.Unreadable"/>. Changes nothing in the save.
        /// </summary>
        public WorldRiverSettings Load(out State state, out bool fromBackup)
        {
            fromBackup = false;
            byte[] first = read(WorldRiverSettings.SaveKey);
            byte[] second = read(BackupKey);
            WorldRiverSettings settings = Parse(first);
            if (settings == null)
            {
                settings = Parse(second);
                fromBackup = settings != null;
            }

            if (settings == null)
            {
                state = first == null && second == null ? State.None : State.Unreadable;
                return null;
            }

            state = settings.Version > WorldRiverSettings.CurrentVersion ? State.Newer : State.Readable;
            return settings;
        }

        /// <summary>Makes both copies the same again where one is missing or cannot be read. The copies keep the version that wrote them.</summary>
        public void Repair()
        {
            byte[] first = read(WorldRiverSettings.SaveKey);
            byte[] second = read(BackupKey);
            if (Parse(first) != null)
            {
                if (second == null || !first.AsSpan().SequenceEqual(second))
                {
                    write(BackupKey, first);
                }
            }
            else if (Parse(second) != null)
            {
                write(WorldRiverSettings.SaveKey, second);
            }
        }

        /// <summary>Locks settings into the save, both copies; what was stored and could not be read is set aside, not lost.</summary>
        public void Lock(WorldRiverSettings settings)
        {
            byte[] earlier = read(WorldRiverSettings.SaveKey);
            if (earlier != null && Parse(earlier) == null)
            {
                write(UnreadableKey, earlier);
            }

            byte[] data = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(settings));
            write(WorldRiverSettings.SaveKey, data);
            write(BackupKey, data);
        }

        /// <summary>Settings from stored data, or null if there is none or it is not a settings object with a version.</summary>
        private static WorldRiverSettings Parse(byte[] data)
        {
            if (data == null)
            {
                return null;
            }

            try
            {
                // Without its version it would pass for this version's settings, with every missing value at its default.
                JObject stored = JObject.Parse(Encoding.UTF8.GetString(data));
                return stored[nameof(WorldRiverSettings.Version)]?.Type == JTokenType.Integer ? stored.ToObject<WorldRiverSettings>() : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }
}
