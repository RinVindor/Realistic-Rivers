using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using RealisticRivers.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;
using Vintagestory.ServerMods;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// The clays of the clay beds on floodplains (see <see cref="Landscape.Alluvium"/>), found in the deposits loaded at
    /// start and not in a list of names: every deposit, the game's or another mod's, that turns ordinary soil into a block
    /// yielding clay. Each keeps the climate and heights its deposit asks for, and its rarity decides how often it is
    /// picked. A clay that lies only in other ground, as the game's fire clay under coal and in bauxite gravel, has no such
    /// deposit and stays where its own puts it.
    /// </summary>
    public sealed class FloodplainClays
    {
        private readonly ICoreServerAPI api;
        private readonly SimulatedLand land;
        private readonly List<Clay> clays = new List<Clay>();
        private readonly ConcurrentDictionary<long, Clay> byBed = new ConcurrentDictionary<long, Clay>();

        public FloodplainClays(ICoreServerAPI api, SimulatedLand land)
        {
            this.api = api;
            this.land = land;
            foreach (DepositVariant deposit in api.ModLoader.GetModSystem<GenDeposits>()?.Deposits ?? Array.Empty<DepositVariant>())
            {
                if (deposit?.GeneratorInst is DiscDepositGenerator disc && deposit.TriesPerChunk > 0 && disc.InBlock != null && disc.PlaceBlock != null)
                {
                    Add(deposit, disc);
                }
            }
        }

        /// <summary>The clays found, one for each deposit.</summary>
        public IReadOnlyList<Clay> Found => clays;

        /// <summary>A clay as one deposit places it.</summary>
        public sealed class Clay
        {
            /// <summary>The block under the ground's surface.</summary>
            public Block Buried { get; init; }

            /// <summary>The block by the id of the soil it takes the place of, grass and all.</summary>
            public Dictionary<int, int> BySoil { get; init; }

            /// <summary>The climate and heights the deposit asks for, or null for any.</summary>
            public ClimateConditions Climate { get; init; }

            /// <summary>How often the clay is picked against the others that occur at a place.</summary>
            public double Weight { get; init; }

            /// <summary>The file the deposit came from.</summary>
            public string Source { get; init; }
        }

        /// <summary>The clay of a bed, or null where none of them occurs.</summary>
        public Clay For(in Landscape.Alluvium.Bed bed)
        {
            long key = CellKey.Of(bed.X, bed.Z);
            if (byBed.TryGetValue(key, out Clay known))
            {
                return known;
            }

            if (byBed.Count > 100000)
            {
                byBed.Clear();
            }

            return byBed.GetOrAdd(key, Pick(bed));
        }

        /// <summary>The clays that occur in a bed at a place.</summary>
        public List<Clay> At(int x, int z)
        {
            (double height, double rain, double temperature) = land.Site(x, z);
            double lift = land.ClimateLift(height);
            int seaLevel = api.World.SeaLevel;
            int ground = seaLevel + (int)Math.Round(height);
            double rainShare = Vintagestory.API.Common.Climate.GetRainFall((int)Math.Round(rain - lift * Landscape.PlainsClimate.RainPerBlock), ground) / 255.0;
            double warmth = temperature - (Math.Max(0, height) - lift) * Landscape.Glaciers.LapseRate;

            // As the game counts a deposit's heights: 0 to 1 up to sea level, 1 to 2 from there to the top of the world.
            int y = ground - Landscape.Alluvium.BedReach;
            double level = y <= seaLevel ? (double)y / seaLevel : 1 + (double)(y - seaLevel) / (api.WorldManager.MapSizeY - seaLevel);
            return clays.Where(clay => clay.Climate is not ClimateConditions needs
                || (rainShare >= needs.MinRain && rainShare <= needs.MaxRain && warmth >= needs.MinTemp && warmth <= needs.MaxTemp && level >= needs.MinY && level <= needs.MaxY)).ToList();
        }

        private Clay Pick(Landscape.Alluvium.Bed bed)
        {
            List<Clay> here = At(bed.X, bed.Z);
            double at = bed.Pick * here.Sum(clay => clay.Weight);
            foreach (Clay clay in here)
            {
                at -= clay.Weight;
                if (at <= 0)
                {
                    return clay;
                }
            }

            return here.LastOrDefault();
        }

        private void Add(DepositVariant deposit, DiscDepositGenerator disc)
        {
            var bySoil = new Dictionary<int, int>();
            Block bare = null;
            foreach (int id in disc.GetBearingBlocks())
            {
                Block soil = api.World.Blocks[id];
                if (soil is not BlockSoil || soil.Variant["fertility"] == null)
                {
                    continue;
                }

                Block clay = PlacedIn(disc, soil);
                if (clay == null || !YieldsClay(clay))
                {
                    continue;
                }

                bySoil[id] = clay.BlockId;
                if (bare == null || soil.Variant["grasscoverage"] == "none")
                {
                    bare = clay;
                }
            }

            if (bare == null)
            {
                return;
            }

            // A deposit may only name the grassy block: under the ground its bare kind lies, where there is one.
            Block buried = bare.Variant["grasscoverage"] == null ? null : api.World.GetBlock(bare.CodeWithVariant("grasscoverage", "none"));
            clays.Add(new Clay
            {
                Buried = buried ?? bare,
                BySoil = bySoil,
                Climate = deposit.Climate,

                // The square root brings them closer: a rare clay stays rarer, but is not lost among the beds.
                Weight = Math.Sqrt(deposit.TriesPerChunk),
                Source = deposit.fromFile,
            });
        }

        /// <summary>The block a deposit puts in the place of another, as the game's <see cref="DepositBlock"/> works it out (checked on 1.22.7 and 1.23), or null.</summary>
        private Block PlacedIn(DiscDepositGenerator disc, Block host)
        {
            DepositBlock place = disc.PlaceBlock;
            AssetLocation code = place.Code.Clone();
            code.Path = code.Path.Replace("{" + disc.InBlock.Name + "}", WildcardUtil.GetWildcardValue(disc.InBlock.Code, host.Code));
            string[] allowed = null;
            if (place.AllowedVariantsByInBlock != null && !place.AllowedVariantsByInBlock.TryGetValue(host.Code, out allowed))
            {
                return null;
            }

            return Array.Find(api.World.SearchBlocks(code), block =>
                (place.AllowedVariants == null || WildcardUtil.Match(code, block.Code, place.AllowedVariants))
                && (allowed == null || allowed.Contains(WildcardUtil.GetWildcardValue(code, block.Code))));
        }

        /// <summary>Whether breaking a block gives clay that can be formed.</summary>
        private static bool YieldsClay(Block block)
        {
            return block.Drops != null && block.Drops.Any(drop => drop?.ResolvedItemstack?.Collectible is ItemClay);
        }
    }
}
