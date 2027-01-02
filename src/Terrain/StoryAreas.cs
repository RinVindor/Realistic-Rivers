using System;
using System.Collections.Generic;
using HarmonyLib;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// The places where the game's story locations asked for land of a set shape (GenMaps.ForceLandformAt): the game
    /// keeps them as land on its ocean map, which the mod's land follows, and makes the ground there the forced
    /// landform. On the mod's own land the ground inside each area is levelled to one height and eased back into the
    /// surrounding land, so the story location sits on even ground as it does in the game's own terrain.
    /// </summary>
    public sealed class StoryAreas
    {
        /// <summary>Blocks beyond an area's radius over which levelled ground eases back into the land around it.</summary>
        public const int EaseBlocks = 96;

        private readonly ICoreServerAPI api;
        private readonly object gate = new object();
        private List<ForceLandform> source;
        private bool lookedUp;
        private (int X, int Z, int Radius, int Ceiling)[] areas = Array.Empty<(int, int, int, int)>();
        private int seenCount = -1;

        private readonly Func<int, int, int> ceilingAt;

        /// <param name="api">The server.</param>
        /// <param name="ceilingAt">Highest level ground of the area centred at a position (see <see cref="StoryGround.CeilingAt"/>), or null for no limit.</param>
        public StoryAreas(ICoreServerAPI api, Func<int, int, int> ceilingAt = null)
        {
            this.api = api;
            this.ceilingAt = ceilingAt;
        }

        /// <summary>Number of story areas known so far.</summary>
        public int Count => areas.Length;

        /// <summary>The areas as the game has them now (story locations are placed when the world first generates).</summary>
        public (int X, int Z, int Radius, int Ceiling)[] Current()
        {
            lock (gate)
            {
                if (!lookedUp)
                {
                    lookedUp = true;

                    // GenMaps.forceLandforms (private List<ForceLandform>), checked on 1.22.7 and 1.23.0-pre4. GenMaps has
                    // a public method to add to it but none to read it.
                    GenMaps maps = api.ModLoader.GetModSystem<GenMaps>();
                    source = maps == null ? null : AccessTools.Field(typeof(GenMaps), "forceLandforms")?.GetValue(maps) as List<ForceLandform>;
                    if (source == null)
                    {
                        api.Logger.Warning("[realisticrivers] The game's story location areas could not be read; story locations get no levelled ground on the mod's own land.");
                    }
                }

                if (source != null && source.Count != seenCount)
                {
                    var list = new List<(int, int, int, int)>();
                    foreach (ForceLandform area in source.ToArray())
                    {
                        if (area?.CenterPos != null)
                        {
                            list.Add((area.CenterPos.X, area.CenterPos.Z, area.Radius, ceilingAt?.Invoke(area.CenterPos.X, area.CenterPos.Z) ?? int.MaxValue));
                        }
                    }

                    areas = list.ToArray();
                    seenCount = source.Count;
                }

                return areas;
            }
        }

        /// <summary>Whether a column lies within an area's radius (on the levelled ground itself, not its easing edge).</summary>
        public static bool Inside(int x, int z, (int X, int Z, int Radius, int Ceiling)[] areas)
        {
            foreach ((int cx, int cz, int radius, _) in areas)
            {
                if ((double)(x - cx) * (x - cx) + (double)(z - cz) * (z - cz) <= (double)radius * radius)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The height an area is levelled to: that of the land at its centre, no lower than the floor and otherwise no higher than the ceiling.</summary>
        public static int LevelAt(int height, int floor, int ceiling)
        {
            return Math.Max(floor, Math.Min(height, ceiling));
        }

        /// <summary>
        /// Ground height after levelling for story areas: inside an area the height at its centre, easing back to
        /// <paramref name="height"/> over <see cref="EaseBlocks"/> beyond its radius.
        /// </summary>
        public static int Level(int x, int z, int height, (int X, int Z, int Radius, int Ceiling)[] areas, System.Func<int, int, int> heightAt, int floor)
        {
            foreach ((int cx, int cz, int radius, int ceiling) in areas)
            {
                double distance = Math.Sqrt((double)(x - cx) * (x - cx) + (double)(z - cz) * (z - cz));
                if (distance >= radius + EaseBlocks)
                {
                    continue;
                }

                int level = LevelAt(heightAt(cx, cz), floor, ceiling);
                double weight = distance <= radius ? 1 : 1 - GameMath.SmoothStep((distance - radius) / EaseBlocks);
                height = (int)Math.Round(height + (level - height) * weight);
            }

            return height;
        }
    }
}
