using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using RealisticRivers.Core;
using RealisticRivers.Planner;

namespace RealisticRivers.Testing
{
    /// <summary>
    /// Plans a square of tiles around a position, without generating any chunks, and reports every river mouth found
    /// there: its drainage area, how high the ground is where a delta would split, and whether a delta was built or why
    /// not. Writes a text report and a map of the square (sea, land, rivers, mouths coloured by outcome).
    /// </summary>
    public sealed class DeltaScan
    {
        /// <summary>Blocks per map pixel.</summary>
        private const int MapScale = 64;

        private readonly RiverPlannerSystem planner;

        public DeltaScan(RiverPlannerSystem planner)
        {
            this.planner = planner;
        }

        /// <summary>The tiles scanned, nearest first: rings of tiles around the centre tile, out to the radius.</summary>
        public List<RiverTile> Tiles { get; } = new List<RiverTile>();

        /// <summary>Every mouth found, with the tile it lies in.</summary>
        public List<(RiverTile Tile, DeltaPlanner.MouthReport Mouth)> Mouths { get; } = new List<(RiverTile, DeltaPlanner.MouthReport)>();

        /// <summary>
        /// Plans the tiles ring by ring around a block position, out to radiusTiles rings. With stopAtDelta it stops
        /// after the first ring that holds a delta. Blocks the calling thread; run it in the background.
        /// </summary>
        public void Scan(int nearX, int nearZ, int radiusTiles, bool stopAtDelta)
        {
            TileCache cache = planner.Tiles;
            int centreX = cache.TileXOf(nearX);
            int centreZ = cache.TileXOf(nearZ);
            for (int ring = 0; ring <= radiusTiles; ring++)
            {
                bool foundDelta = false;
                for (int dz = -ring; dz <= ring; dz++)
                {
                    for (int dx = -ring; dx <= ring; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != ring)
                        {
                            continue;
                        }

                        int tileX = centreX + dx;
                        int tileZ = centreZ + dz;
                        if (tileX < 0 || tileZ < 0 || (long)tileX * cache.World.TileSize >= planner.Settings.MapSizeX || (long)tileZ * cache.World.TileSize >= planner.Settings.MapSizeZ)
                        {
                            continue;
                        }

                        RiverTile tile = cache.Get(tileX, tileZ);
                        Tiles.Add(tile);
                        foreach (DeltaPlanner.MouthReport mouth in tile.Mouths)
                        {
                            Mouths.Add((tile, mouth));
                            foundDelta |= mouth.Outcome == "delta";
                        }
                    }
                }

                if (stopAtDelta && foundDelta)
                {
                    return;
                }
            }
        }

        /// <summary>The delta of the largest river found (the nearest of equal ones), if any.</summary>
        public (RiverTile Tile, DeltaPlanner.MouthReport Mouth)? LargestDelta(int nearX, int nearZ)
        {
            (RiverTile, DeltaPlanner.MouthReport)? best = null;
            double bestArea = 0;
            double bestDistance = double.MaxValue;
            foreach ((RiverTile tile, DeltaPlanner.MouthReport mouth) in Mouths)
            {
                if (mouth.Outcome != "delta")
                {
                    continue;
                }

                double distance = Math.Sqrt((mouth.X - nearX) * (mouth.X - nearX) + (mouth.Z - nearZ) * (mouth.Z - nearZ));
                if (mouth.AreaKm2 > bestArea || (mouth.AreaKm2 == bestArea && distance < bestDistance))
                {
                    bestArea = mouth.AreaKm2;
                    bestDistance = distance;
                    best = (tile, mouth);
                }
            }

            return best;
        }

        /// <summary>Writes deltascan_&lt;name&gt;.txt and .png to a folder and returns a one-paragraph summary.</summary>
        public string WriteReport(string folder, string name, int nearX, int nearZ)
        {
            var report = new StringBuilder();
            int seaLevel = planner.Settings.SeaLevel;
            report.AppendLine(Invariant($"Delta scan around x {nearX}, z {nearZ}: {Tiles.Count} tiles, seed {planner.Settings.Seed}, sea level {seaLevel}."));
            report.AppendLine(Invariant($"A delta needs {planner.World.DeltaMinAreaKm2:0} km² of rain-weighted drainage at the coast and ground at most {DeltaPlanner.MaxApexRise} blocks above sea level at the apex."));
            report.AppendLine();

            var outcomes = Mouths.GroupBy(m => m.Mouth.Outcome ?? "?").OrderByDescending(g => g.Count());
            report.AppendLine("Mouths by outcome: " + string.Join(", ", outcomes.Select(g => $"{g.Key} {g.Count()}")));

            double[] bounds = { 10, 25, 50, 100, 250, double.MaxValue };
            report.Append("Mouths by drainage area:");
            double lower = 0;
            foreach (double high in bounds)
            {
                int count = Mouths.Count(m => m.Mouth.AreaKm2 >= lower && m.Mouth.AreaKm2 < high);
                report.Append(Invariant($" {lower:0}-{(high == double.MaxValue ? "up" : high.ToString("0", CultureInfo.InvariantCulture))} km²: {count};"));
                lower = high;
            }

            report.AppendLine();
            foreach (double from in new[] { 10.0, planner.World.DeltaMinAreaKm2 })
            {
                var measured = Mouths.Where(m => m.Mouth.AreaKm2 >= from && m.Mouth.ApexRise != int.MinValue).ToList();
                if (measured.Count > 0)
                {
                    int low = measured.Count(m => m.Mouth.ApexRise <= DeltaPlanner.MaxApexRise);
                    report.AppendLine(Invariant($"Mouths of {from:0} km² and up: {measured.Count}, of which {low} have the apex at most {DeltaPlanner.MaxApexRise} blocks above sea level. Apex rises: ") + string.Join(" ", measured.Select(m => m.Mouth.ApexRise.ToString(CultureInfo.InvariantCulture))));
                }
            }

            report.AppendLine();
            report.AppendLine("tileX\ttileZ\tx\tz\tareaKm2\tapexRise\toutcome\tbranches");
            foreach ((RiverTile tile, DeltaPlanner.MouthReport mouth) in Mouths.OrderByDescending(m => m.Mouth.AreaKm2))
            {
                string rise = mouth.ApexRise == int.MinValue ? "-" : mouth.ApexRise.ToString(CultureInfo.InvariantCulture);
                report.AppendLine(Invariant($"{tile.TileX}\t{tile.TileZ}\t{mouth.X:0}\t{mouth.Z:0}\t{mouth.AreaKm2:0.#}\t{rise}\t{mouth.Outcome}\t{mouth.Branches}"));
            }

            File.WriteAllText(Path.Combine(folder, "deltascan_" + name + ".txt"), report.ToString());
            DrawMap(Path.Combine(folder, "deltascan_" + name + ".png"));

            int deltas = Mouths.Count(m => m.Mouth.Outcome == "delta");
            int steep = Mouths.Count(m => m.Mouth.Outcome == "steep");
            int small = Mouths.Count(m => m.Mouth.Outcome == "small");
            double largest = Mouths.Count > 0 ? Mouths.Max(m => m.Mouth.AreaKm2) : 0;
            return Invariant($"Delta scan: {Tiles.Count} tiles, {Mouths.Count} river mouths, {deltas} deltas, {steep} too steep, {small} too small; largest river at its mouth drains {largest:0} km².");
        }

        private void DrawMap(string path)
        {
            if (Tiles.Count == 0)
            {
                return;
            }

            int size = Tiles[0].Size;
            int minTileX = Tiles.Min(t => t.TileX);
            int minTileZ = Tiles.Min(t => t.TileZ);
            int tilesX = Tiles.Max(t => t.TileX) - minTileX + 1;
            int tilesZ = Tiles.Max(t => t.TileZ) - minTileZ + 1;
            int pixelsPerTile = size / MapScale;
            int width = tilesX * pixelsPerTile;
            int height = tilesZ * pixelsPerTile;
            var rgb = new byte[width * height * 3];
            int seaLevel = planner.Settings.SeaLevel;
            long originX = (long)minTileX * size;
            long originZ = (long)minTileZ * size;

            foreach (RiverTile tile in Tiles)
            {
                PlanningGrid grid = tile.Grid;
                int baseX = (tile.TileX - minTileX) * pixelsPerTile;
                int baseZ = (tile.TileZ - minTileZ) * pixelsPerTile;
                for (int pz = 0; pz < pixelsPerTile; pz++)
                {
                    for (int px = 0; px < pixelsPerTile; px++)
                    {
                        int cell = grid.CellAt(tile.OriginX + px * MapScale + MapScale / 2, tile.OriginZ + pz * MapScale + MapScale / 2);
                        (byte r, byte g, byte b) = cell < 0 ? ((byte)0, (byte)0, (byte)0) : Ground(grid.Sea[cell], grid.Heights[cell] - seaLevel);
                        int index = ((baseZ + pz) * width + baseX + px) * 3;
                        rgb[index] = r;
                        rgb[index + 1] = g;
                        rgb[index + 2] = b;
                    }
                }

                for (int p = 0; p < tile.PointCount; p++)
                {
                    if (tile.HalfWidth[p] >= 2)
                    {
                        int radius = tile.HalfWidth[p] >= 6 ? 1 : 0;
                        Dot(rgb, width, height, (int)((tile.X[p] - originX) / MapScale), (int)((tile.Z[p] - originZ) / MapScale), radius, (20, 40, 160));
                    }
                }

                // Tile edges, faint.
                for (int i = 0; i < pixelsPerTile; i++)
                {
                    Dot(rgb, width, height, baseX + i, baseZ, 0, (90, 90, 90));
                    Dot(rgb, width, height, baseX, baseZ + i, 0, (90, 90, 90));
                }
            }

            foreach ((RiverTile _, DeltaPlanner.MouthReport mouth) in Mouths)
            {
                (byte, byte, byte) colour = mouth.Outcome switch
                {
                    "delta" => (255, 0, 255),
                    "steep" => (230, 30, 30),
                    "small" => (250, 220, 40),
                    _ => (255, 255, 255),
                };
                int radius = mouth.AreaKm2 >= planner.World.DeltaMinAreaKm2 ? 5 : mouth.AreaKm2 >= 30 ? 3 : 1;
                Dot(rgb, width, height, (int)((mouth.X - originX) / MapScale), (int)((mouth.Z - originZ) / MapScale), radius, colour);
            }

            PngWriter.Write(path, width, height, rgb);
        }

        private static (byte, byte, byte) Ground(bool sea, double rise)
        {
            if (sea)
            {
                return (40, 90, 170);
            }

            double t = Math.Clamp(rise / 120.0, 0, 1);
            return ((byte)(110 + 110 * t), (byte)(170 - 30 * t), (byte)(90 + 80 * t));
        }

        private static void Dot(byte[] rgb, int width, int height, int x, int z, int radius, (byte R, byte G, byte B) colour)
        {
            for (int dz = -radius; dz <= radius; dz++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    int px = x + dx;
                    int pz = z + dz;
                    if (px < 0 || pz < 0 || px >= width || pz >= height || dx * dx + dz * dz > radius * radius + radius)
                    {
                        continue;
                    }

                    int index = (pz * width + px) * 3;
                    rgb[index] = colour.R;
                    rgb[index + 1] = colour.G;
                    rgb[index + 2] = colour.B;
                }
            }
        }

        private static string Invariant(FormattableString report)
        {
            return report.ToString(CultureInfo.InvariantCulture);
        }
    }
}
