using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Server;
using Vintagestory.GameContent;
using Vintagestory.ServerMods;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// Stands the game's story locations on the mod's own land. The game places some of them (the village, the Devastation's
    /// tower, Tobias' cave) at a fixed height from sea level, where its own terrain is level; the mod's land is higher there,
    /// which buried them. Each is raised by as much as the level ground around it lies above the sea. Locations that follow
    /// the ground by themselves, and the underground Resonance Archive, are left to the game.
    /// </summary>
    public sealed class StoryGround
    {
        /// <summary>Blocks kept free over a location's highest building; the creature circling the Devastation's tower needs about 15.</summary>
        public const int Headroom = 24;

        /// <summary>The Devastation's location, whose other parts take their heights from its centre.</summary>
        private const string Devastation = "devastationarea";

        /// <summary>Height above sea level at which the game first spawns the creature over the Devastation (ModSystemDevastationEffects.loadErel).</summary>
        private const int ErelHeight = 90;

        /// <summary>The game's dimension for the Devastation as it was in the past.</summary>
        private const int PastDimension = 2;

        private readonly ICoreServerAPI api;
        private readonly GenStoryStructures stories;

        // WorldGenStoryStructure.schematicData (internal BlockSchematicPartial), checked on 1.22.7 and 1.23.0-pre.5: its
        // OffsetY is the one height the game adds to sea level each time it places a part of the building.
        private readonly AccessTools.FieldRef<WorldGenStoryStructure, BlockSchematicPartial> schematicOf;
        // Read by name: the placement's type is in another namespace in 1.23 than in 1.22, and one build runs on both.
        private readonly FieldInfo placement = AccessTools.Field(typeof(WorldGenStoryStructure), "Placement");

        private readonly ConcurrentDictionary<WorldGenStoryStructure, int> offsets = new ConcurrentDictionary<WorldGenStoryStructure, int>();
        private int devastationLift;

        public StoryGround(ICoreServerAPI api)
        {
            this.api = api;
            stories = api.ModLoader.GetModSystem<GenStoryStructures>();
            if (AccessTools.Field(typeof(WorldGenStoryStructure), "schematicData")?.FieldType != typeof(BlockSchematicPartial) || placement == null)
            {
                api.Logger.Warning("[realisticrivers] The buildings of the game's story locations could not be read; some may stand below the ground on the mod's own land.");
                return;
            }

            schematicOf = AccessTools.FieldRefAccess<WorldGenStoryStructure, BlockSchematicPartial>("schematicData");
            api.Event.OnEntitySpawn += RaiseErel;
        }

        /// <summary>Highest level ground, in blocks, on which the building of the location centred at a position fits under the top of the world.</summary>
        public int CeilingAt(int x, int z)
        {
            foreach ((WorldGenStoryStructure structure, StoryStructureLocation location, BlockSchematicPartial building) in Placed())
            {
                if (location.CenterPos.X == x && location.CenterPos.Z == z)
                {
                    bool underground = !OnSurface(structure) && !structure.UseWorldgenHeight;
                    return Ceiling(api.WorldManager.MapSizeY, underground ? 0 : building.SizeY + OffsetOf(structure, building));
                }
            }

            return int.MaxValue;
        }

        /// <summary>Highest level ground under a building that rises so many blocks above it.</summary>
        public static int Ceiling(int mapSizeY, int rise)
        {
            return mapSizeY - Headroom - rise;
        }

        /// <summary>
        /// Raises the locations the game places from sea level to the ground. One whose building has been started stays
        /// where it is. The height is kept in the save, so later starts take it from there.
        /// </summary>
        /// <param name="groundAt">Height of the level ground at a location centred at a position.</param>
        public void Raise(System.Func<int, int, int> groundAt)
        {
            int sea = api.World.SeaLevel;
            foreach ((WorldGenStoryStructure structure, StoryStructureLocation location, BlockSchematicPartial building) in Placed())
            {
                if (!OnSurface(structure) || structure.UseWorldgenHeight)
                {
                    continue;
                }

                int unraised = sea + OffsetOf(structure, building);
                int bottom = location.CenterPos.Y;
                if (bottom <= unraised)
                {
                    if (location.DidGenerate)
                    {
                        continue;
                    }

                    bottom = unraised + groundAt(location.CenterPos.X, location.CenterPos.Z) - sea;
                }

                if (building.OffsetY != bottom - sea)
                {
                    building.OffsetY = bottom - sea;
                    MoveTo(structure, location, building, bottom);
                }
            }
        }

        /// <summary>The story locations that have a place in this world, with their buildings.</summary>
        private IEnumerable<(WorldGenStoryStructure Structure, StoryStructureLocation Location, BlockSchematicPartial Building)> Placed()
        {
            // Without story content the game reads no story structures at all.
            WorldGenStoryStructure[] structures = schematicOf == null ? null : ((IStoryStructureSystem)stories)?.scfg?.Structures;
            foreach (WorldGenStoryStructure structure in structures ?? Array.Empty<WorldGenStoryStructure>())
            {
                StoryStructureLocation location = stories.Structures.Get(structure.Code);
                BlockSchematicPartial building = schematicOf(structure);
                if (location?.CenterPos != null && building != null)
                {
                    yield return (structure, location, building);
                }
            }
        }

        /// <summary>Whether the game places the building from sea level (unless it has UseWorldgenHeight).</summary>
        private bool OnSurface(WorldGenStoryStructure structure)
        {
            return placement.GetValue(structure)?.ToString() == "Surface";
        }

        /// <summary>The height from sea level or the ground that the game gives a building, before any raising.</summary>
        private int OffsetOf(WorldGenStoryStructure structure, BlockSchematicPartial building)
        {
            return offsets.GetOrAdd(structure, _ => building.OffsetY);
        }

        private void MoveTo(WorldGenStoryStructure structure, StoryStructureLocation location, BlockSchematicPartial building, int bottom)
        {
            location.CenterPos.Y = bottom;
            if (location.Location != null)
            {
                location.Location.Y1 = bottom;
                location.Location.Y2 = bottom + building.SizeY;
            }

            stories.StoryStructureInstancesDirty = true;
            if (structure.Code != Devastation)
            {
                return;
            }

            // The game took these from the centre's height as its generators started (GenDevastationLayer.InitWorldGen).
            devastationLift = bottom - api.World.SeaLevel - OffsetOf(structure, building);
            api.ModLoader.GetModSystem<Timeswitch>()?.SetupDim2TowerGeneration(location, stories);
            ModSystemDevastationEffects effects = api.ModLoader.GetModSystem<ModSystemDevastationEffects>();
            if (effects != null)
            {
                effects.DevaLocationPresent = location.CenterPos.ToVec3d();
                effects.DevaLocationPast = location.CenterPos.Copy().SetDimension(PastDimension).ToVec3d();
            }
        }

        /// <summary>The game first spawns the creature over the Devastation at a fixed height from sea level; here it starts as high above the raised tower.</summary>
        private void RaiseErel(Entity entity)
        {
            if (devastationLift > 0 && entity.Code?.Path == "erel-corrupted" && entity.Pos.Dimension == 0 && entity.Pos.Y == api.World.SeaLevel + ErelHeight)
            {
                entity.Pos.Y += devastationLift;
            }
        }
    }
}
