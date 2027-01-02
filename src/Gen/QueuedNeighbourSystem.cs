using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace RealisticRivers.Gen
{
    /// <summary>
    /// Saves memory while chunks are made, in any world. Before each step of a chunk column the game asks whether the
    /// eight columns around it are far enough along, and every world generation thread asks this again for every column
    /// that waits, about a thousand times a second. Each answer made up to four small objects that were dropped at once:
    /// over a fifth of all memory used for new chunks, and the clean-up stops every thread. Here the same answer is given
    /// without them. Where a neighbour has to be queued or asked to go further, the game does it itself.
    /// </summary>
    public sealed class QueuedNeighbourSystem : ModSystem
    {
        public const string HarmonyId = "realisticrivers.queuedneighbours";

        private static ICoreServerAPI sapi;
        private static IRequests requests;
        private static bool failed;

        private Harmony harmony;

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Server;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            // Q14: the game makes these objects on every call, whether it needs them or not. Q4: ChunkServerThread's
            // EnsureMinimumWorldgenPassAt and requestedChunkColumns (with its elementsByIndex), and ChunkColumnLoadRequest's
            // clientIds, untilPass and CurrentIncompletePass_AsInt are not in its API; checked on 1.22.7 and 1.23.0-rc.1.
            // Looked up once; any missing = the game answers itself.
            MethodInfo ensure = AccessTools.Method("Vintagestory.Server.ChunkServerThread:EnsureMinimumWorldgenPassAt");
            requests = Find(ensure);
            if (requests == null)
            {
                api.Logger.Notification("[realisticrivers] The queue of chunks being made was not found in this game version; making them takes some more memory.");
                return;
            }

            sapi = api;
            failed = false;
            harmony = new Harmony(HarmonyId);
            harmony.Patch(ensure, prefix: new HarmonyMethod(typeof(QueuedNeighbourSystem), TakesRequest(ensure) ? nameof(EnsurePrefix) : nameof(EnsurePrefixWithTime)));
        }

        public override void Dispose()
        {
            harmony?.UnpatchAll(HarmonyId);
            harmony = null;
            requests = null;
            sapi = null;
        }

        /// <summary>Whether the last argument is the waiting column's request, as in 1.23, and not only its time, as in 1.22.</summary>
        private static bool TakesRequest(MethodInfo ensure)
        {
            return ensure.GetParameters()[4].ParameterType != typeof(long);
        }

        /// <summary>Access to the game's queue, or null where it does not look as expected.</summary>
        private static IRequests Find(MethodInfo ensure)
        {
            Type[] expected = { typeof(long), typeof(int), typeof(int), typeof(int) };
            ParameterInfo[] parameters = ensure?.GetParameters();
            if (ensure?.ReturnType != typeof(bool) || parameters.Length != 5 || !Array.TrueForAll(parameters[..4], parameter => parameter.ParameterType == expected[parameter.Position]))
            {
                return null;
            }

            FieldInfo queue = AccessTools.Field(ensure.DeclaringType, "requestedChunkColumns");
            FieldInfo byIndex = queue == null ? null : AccessTools.Field(queue.FieldType, "elementsByIndex");
            Type[] held = byIndex?.FieldType.GetGenericArguments();
            if (held?.Length != 2 || held[1].IsValueType || byIndex.FieldType != typeof(ConcurrentDictionary<,>).MakeGenericType(typeof(long), held[1])
                || (TakesRequest(ensure) && parameters[4].ParameterType != held[1]))
            {
                return null;
            }

            Type request = held[1];
            FieldInfo clients = AccessTools.Field(request, "clientIds");
            FieldInfo until = AccessTools.Field(request, "untilPass");
            MethodInfo pass = AccessTools.PropertyGetter(request, "CurrentIncompletePass_AsInt");
            if (clients?.FieldType != typeof(HashSet<int>) || until?.FieldType != typeof(int) || pass?.ReturnType != typeof(int))
            {
                return null;
            }

            return (IRequests)Activator.CreateInstance(typeof(Requests<>).MakeGenericType(request), queue, byIndex, clients, until, pass);
        }

        /// <summary>
        /// Answers whether a chunk column is past a step, for a column beside it that waits for that; where the neighbour is
        /// not queued for that step yet, the game goes on as usual.
        /// </summary>
        /// <param name="__instance">The game's chunk thread.</param>
        /// <param name="__0">Index of the neighbour's map chunk.</param>
        /// <param name="__1">Chunk x of the neighbour.</param>
        /// <param name="__2">Chunk z of the neighbour.</param>
        /// <param name="__3">The step it has to be past.</param>
        /// <param name="__4">The request of the column that waits.</param>
        /// <param name="__result">The answer.</param>
        public static bool EnsurePrefix(object __instance, long __0, int __1, int __2, int __3, object __4, ref bool __result)
        {
            return Ask(__instance, __0, __1, __2, __3, __4, ref __result);
        }

        /// <summary><see cref="EnsurePrefix"/> for 1.22, whose queue does not pass on who waits.</summary>
        public static bool EnsurePrefixWithTime(object __instance, long __0, int __1, int __2, int __3, ref bool __result)
        {
            return Ask(__instance, __0, __1, __2, __3, null, ref __result);
        }

        /// <summary>Gives the answer, or true where the game has to give it itself.</summary>
        private static bool Ask(object chunkThread, long index, int chunkX, int chunkZ, int step, object waiting, ref bool answer)
        {
            if (failed || sapi == null)
            {
                return true;
            }

            try
            {
                bool? past = sapi.WorldManager.GetMapChunk(chunkX, chunkZ)?.CurrentPass == EnumWorldGenPass.Done ? true : requests.Past(chunkThread, index, step, waiting);
                answer = past == true;
                return past == null;
            }
            catch (Exception e)
            {
                failed = true;
                sapi.Logger.Warning("[realisticrivers] Reading the queue of chunks being made failed; the game does it itself from now on. {0}", e);
                return true;
            }
        }

        private interface IRequests
        {
            /// <summary>Whether a queued chunk column is past a step, or null where it has to be queued for it first. <paramref name="waiting"/> is the request that asks, or null.</summary>
            bool? Past(object chunkThread, long index, int step, object waiting);
        }

        private sealed class Requests<TRequest> : IRequests
            where TRequest : class
        {
            private readonly AccessTools.FieldRef<object, object> queue;
            private readonly AccessTools.FieldRef<object, ConcurrentDictionary<long, TRequest>> byIndex;
            private readonly AccessTools.FieldRef<object, HashSet<int>> clients;
            private readonly AccessTools.FieldRef<object, int> until;
            private readonly System.Func<TRequest, int> pass;

            public Requests(FieldInfo queue, FieldInfo byIndex, FieldInfo clients, FieldInfo until, MethodInfo pass)
            {
                this.queue = AccessTools.FieldRefAccess<object, object>(queue);
                this.byIndex = AccessTools.FieldRefAccess<object, ConcurrentDictionary<long, TRequest>>(byIndex);
                this.clients = AccessTools.FieldRefAccess<object, HashSet<int>>(clients);
                this.until = AccessTools.FieldRefAccess<object, int>(until);
                this.pass = pass.CreateDelegate<System.Func<TRequest, int>>();
            }

            public bool? Past(object chunkThread, long index, int step, object waiting)
            {
                if (!byIndex(queue(chunkThread)).TryGetValue(index, out TRequest neighbour))
                {
                    return null;
                }

                bool past = pass(neighbour) >= step;
                if (!past && until(neighbour) < step)
                {
                    return null;
                }

                if (waiting == null)
                {
                    return past;
                }

                // Whoever waits for the one column waits for the other too.
                HashSet<int> known = clients(neighbour);
                foreach (int client in clients(waiting))
                {
                    if (!known.Contains(client))
                    {
                        known.Add(client);
                    }
                }

                return past;
            }
        }
    }
}
