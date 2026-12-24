using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using RealisticRivers.Landscape;
using RealisticRivers.Planner;
using RealisticRivers.Vanilla;

namespace RealisticRivers.Commands
{
    /// <summary>
    /// Finds dry land beside the sea nearest to a point: the coast, or the mouth of a river that runs into the sea. Used
    /// by the <c>coast</c> and <c>mouth</c> commands to take a player there from spawn. The sea is looked for on the
    /// game's ocean map first (cheap, and on own land the same map the land is built from), then the exact spot is read
    /// from the world's ground, which builds the land there if it is not built yet.
    /// </summary>
    public sealed class ShoreFinder
    {
        /// <summary>Spacing of the first, coarse search for the sea, in blocks.</summary>
        public const int CoarseStep = 128;

        /// <summary>Steps, in blocks, taken from the sea back toward the start to find the last dry column.</summary>
        private const int FineStep = 2;

        /// <summary>Blocks inland from the water's edge that the spot is moved, so it is not on the beach's last block.</summary>
        private const int Inland = 4;

        private readonly RiverPlannerSystem planner;

        public ShoreFinder(RiverPlannerSystem planner)
        {
            this.planner = planner;
        }

        /// <summary>A dry spot found: its block position and ground height, and how far it is from the start.</summary>
        public readonly struct Spot
        {
            public Spot(int x, int z, int groundY, double distance)
            {
                X = x;
                Z = z;
                GroundY = groundY;
                Distance = distance;
            }

            public int X { get; }

            public int Z { get; }

            public int GroundY { get; }

            public double Distance { get; }
        }

        /// <summary>
        /// The dry column at the edge of the sea nearest to a start point, searching out to maxDistance blocks; null if
        /// there is no sea that close.
        /// </summary>
        public Spot? NearestCoast(int startX, int startZ, int maxDistance)
        {
            var noise = new WorldgenNoiseSet(planner.Settings);
            (int seaX, int seaZ)? sea = NearestSea(noise, startX, startZ, maxDistance);
            if (sea == null)
            {
                return null;
            }

            return LastDryToward(sea.Value.seaX, sea.Value.seaZ, startX, startZ);
        }

        /// <summary>
        /// A dry spot on the bank of the planned river whose mouth into the sea is nearest to a start point, planning the
        /// 16 km tiles out to rings tiles around the start's tile, nearest ring first; null if no river reaches the sea
        /// there.
        /// </summary>
        public (Spot Spot, double WidthBlocks)? NearestMouth(int startX, int startZ, int rings)
        {
            TileCache tiles = planner.Tiles;
            int tileX = tiles.TileXOf(startX);
            int tileZ = tiles.TileXOf(startZ);
            (Spot Spot, double WidthBlocks)? best = null;
            for (int ring = 0; ring <= rings; ring++)
            {
                var keys = new List<(int X, int Z)>();
                for (int dz = -ring; dz <= ring; dz++)
                {
                    for (int dx = -ring; dx <= ring; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dz)) == ring)
                        {
                            keys.Add((tileX + dx, tileZ + dz));
                        }
                    }
                }

                var found = new (Spot Spot, double WidthBlocks)?[keys.Count];
                Parallel.For(0, keys.Count, k =>
                {
                    RiverTile tile = tiles.Get(keys[k].X, keys[k].Z);
                    if (tile != null)
                    {
                        found[k] = NearestMouthIn(tile, startX, startZ);
                    }
                });

                foreach ((Spot Spot, double WidthBlocks)? candidate in found)
                {
                    if (candidate != null && (best == null || candidate.Value.Spot.Distance < best.Value.Spot.Distance))
                    {
                        best = candidate;
                    }
                }

                // A mouth in the next ring can be nearer than one found near this ring's far corner, but not nearer than
                // one within this ring's inner reach.
                if (best != null && best.Value.Spot.Distance <= (double)ring * tiles.World.TileSize)
                {
                    break;
                }
            }

            return best;
        }

        private (Spot Spot, double WidthBlocks)? NearestMouthIn(RiverTile tile, int startX, int startZ)
        {
            IGround ground = planner.Ground;
            (Spot Spot, double WidthBlocks)? best = null;
            for (int chain = 0; chain < tile.ChainCount; chain++)
            {
                if (tile.ChainIsDistributary[chain] || tile.ChainForms[chain] != ChainForm.Course)
                {
                    continue;
                }

                int first = tile.ChainStart[chain];
                int last = tile.ChainEnd(chain) - 1;
                if (last <= first)
                {
                    continue;
                }

                double mouthDistance = Distance(tile.X[last], tile.Z[last], startX, startZ);
                if (best != null && mouthDistance >= best.Value.Spot.Distance + 512)
                {
                    continue;
                }

                if (!ground.At((int)Math.Round(tile.X[last]), (int)Math.Round(tile.Z[last])).SaltWater)
                {
                    continue;
                }

                // Walk upstream from the mouth to the first point with dry land beside the channel.
                for (int p = last; p > first && last - p < 200; p--)
                {
                    double fx = tile.X[p] - tile.X[p - 1];
                    double fz = tile.Z[p] - tile.Z[p - 1];
                    double length = Math.Sqrt(fx * fx + fz * fz);
                    if (length < 1e-6)
                    {
                        continue;
                    }

                    double offset = tile.HalfWidth[p] + 6;
                    Spot? spot = null;
                    foreach (int side in new[] { 1, -1 })
                    {
                        int x = (int)Math.Round(tile.X[p] - side * fz / length * offset);
                        int z = (int)Math.Round(tile.Z[p] + side * fx / length * offset);
                        GroundColumn column = ground.At(x, z);
                        if (!column.SaltWater && column.Height >= ground.SeaLevel)
                        {
                            spot = new Spot(x, z, column.Height, Distance(x, z, startX, startZ));
                            break;
                        }
                    }

                    if (spot != null)
                    {
                        if (best == null || spot.Value.Distance < best.Value.Spot.Distance)
                        {
                            best = (spot.Value, tile.HalfWidth[p] * 2);
                        }

                        break;
                    }
                }
            }

            return best;
        }

        /// <summary>
        /// The nearest point of open sea, searched ring by ring outward: the ocean map marks where the sea may be, and
        /// the world's ground confirms it. On own land the map's shallowest values (the edge of a shelf, or a slight dip
        /// of the plates' crust far inland) can lie under land the simulation raised well above sea level, so a point
        /// counts only where the ground there is below sea level.
        /// </summary>
        private (int X, int Z)? NearestSea(WorldgenNoiseSet noise, int startX, int startZ, int maxDistance)
        {
            IGround ground = planner.Ground;
            int maxRing = maxDistance / CoarseStep;
            float oceanBlocksPerUnit = planner.Settings.MapSizeY / 256 * 0.33333f;
            var candidates = new List<(int X, int Z, double Distance)>();
            for (int ring = 0; ring <= maxRing; ring++)
            {
                candidates.Clear();
                for (int dz = -ring; dz <= ring; dz++)
                {
                    int step = Math.Abs(dz) == ring ? 1 : 2 * ring;
                    for (int dx = -ring; dx <= ring; dx += Math.Max(1, step))
                    {
                        int x = startX + dx * CoarseStep;
                        int z = startZ + dz * CoarseStep;
                        if (x < 0 || z < 0 || x >= planner.Settings.MapSizeX || z >= planner.Settings.MapSizeZ)
                        {
                            continue;
                        }

                        // The ocean generator at this one cell, as the region maps would hold it, without building whole regions.
                        int value = noise.OceanGen.GenLayer(x / Continents.OceanCell, z / Continents.OceanCell, 1, 1)[0];
                        if (value * oceanBlocksPerUnit > 2)
                        {
                            candidates.Add((x, z, Distance(x, z, startX, startZ)));
                        }
                    }
                }

                candidates.Sort((a, b) => a.Distance.CompareTo(b.Distance));
                foreach ((int x, int z, _) in candidates)
                {
                    GroundColumn column = ground.At(x, z);
                    if (column.SaltWater && column.Height < ground.SeaLevel)
                    {
                        return (x, z);
                    }
                }
            }

            return null;
        }

        /// <summary>From a point in the sea, the first dry column on the straight line back toward the start, moved a little inland.</summary>
        private Spot? LastDryToward(int seaX, int seaZ, int startX, int startZ)
        {
            IGround ground = planner.Ground;
            double length = Distance(seaX, seaZ, startX, startZ);
            if (length < 1)
            {
                return null;
            }

            double ux = (startX - seaX) / length;
            double uz = (startZ - seaZ) / length;
            for (double walked = 0; walked <= length; walked += FineStep)
            {
                int x = (int)Math.Round(seaX + ux * walked);
                int z = (int)Math.Round(seaZ + uz * walked);
                GroundColumn column = ground.At(x, z);
                if (column.SaltWater || column.Height < ground.SeaLevel)
                {
                    continue;
                }

                int ix = (int)Math.Round(x + ux * Inland);
                int iz = (int)Math.Round(z + uz * Inland);
                GroundColumn inland = ground.At(ix, iz);
                if (!inland.SaltWater && inland.Height >= ground.SeaLevel)
                {
                    return new Spot(ix, iz, inland.Height, Distance(ix, iz, startX, startZ));
                }

                return new Spot(x, z, column.Height, Distance(x, z, startX, startZ));
            }

            return null;
        }

        private static double Distance(double x, double z, double startX, double startZ)
        {
            return Math.Sqrt((x - startX) * (x - startX) + (z - startZ) * (z - startZ));
        }
    }
}
