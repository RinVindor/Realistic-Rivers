using System;
using System.Collections.Concurrent;
using System.Threading;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace RealisticRivers.Gen
{
    /// <summary>
    /// Reports chunk columns that generated without their planned land or rivers because making them failed even after
    /// trying again. The log names every area it happened in, so the place can be found and regenerated, without a line
    /// for every one of the thousands of chunk columns one failed 16 km tile can touch; players are told once a session.
    /// </summary>
    public sealed class GenerationFailures
    {
        /// <summary>Side of the areas the log names once each, in chunks: 512 blocks.</summary>
        public const int AreaChunks = 16;

        private const int ChunkSize = 32;

        /// <summary>Failures logged with the whole error; later ones give its message only.</summary>
        private const int FullErrors = 3;

        private readonly ICoreServerAPI api;
        private readonly ConcurrentDictionary<(string What, int X, int Z), bool> areas = new ConcurrentDictionary<(string What, int X, int Z), bool>();
        private int logged;
        private int told;
        private long count;
        private bool stopping;

        public GenerationFailures(ICoreServerAPI api)
        {
            this.api = api;
        }

        /// <summary>Times this session that a chunk column went without something planned for it.</summary>
        public long Count => Interlocked.Read(ref count);

        /// <summary>
        /// Whether the game is closing. What fails from then on was only cut short, and <see cref="UnfinishedColumnSystem"/>
        /// keeps it out of the save, so it is not reported.
        /// </summary>
        public bool Stopping => Volatile.Read(ref stopping);

        /// <summary>Marks the game as closing. Call it before anything that generation needs is let go.</summary>
        public void Stop()
        {
            Volatile.Write(ref stopping, true);
        }

        /// <summary>Records one chunk column. Safe to call from any thread.</summary>
        /// <param name="what">What went wrong and what the chunk column gets instead, as a clause.</param>
        /// <param name="chunkX">Chunk x of the column.</param>
        /// <param name="chunkZ">Chunk z of the column.</param>
        /// <param name="error">The last error.</param>
        public void Report(string what, int chunkX, int chunkZ, Exception error)
        {
            if (Stopping)
            {
                return;
            }

            Interlocked.Increment(ref count);
            if (!areas.TryAdd((what, chunkX / AreaChunks, chunkZ / AreaChunks), true))
            {
                return;
            }

            // Builds run side by side, so one fault can come wrapped with its copies from other threads; the first says it.
            Exception cause = error is AggregateException several ? several.Flatten().InnerExceptions[0].GetBaseException() : error.GetBaseException();
            string detail = Interlocked.Increment(ref logged) <= FullErrors ? cause.ToString() : cause.Message;
            api.Logger.Error("[realisticrivers] {0}: chunk column {1}, {2} (block {3}, {4}) and perhaps others within {5} blocks. {6}", what, chunkX, chunkZ, chunkX * ChunkSize, chunkZ * ChunkSize, AreaChunks * ChunkSize, detail);
            if (Interlocked.Exchange(ref told, 1) == 0)
            {
                string message = $"[Realistic World] Some land near block {chunkX * ChunkSize}, {chunkZ * ChunkSize} could not be made as planned. The server log (server-main.log) lists the places.";
                api.Event.EnqueueMainThreadTask(() => api.BroadcastMessageToAllGroups(message, EnumChatType.Notification), "realisticrivers-failures");
            }
        }
    }
}
