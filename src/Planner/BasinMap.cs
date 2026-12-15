using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Threading;
using RealisticRivers.Vanilla;

namespace RealisticRivers.Planner
{
    /// <summary>
    /// The whole-world drainage map: one coarse cell per few thousand blocks, sampled from predicted vanilla terrain
    /// once per world and saved with it. It decides where the large rivers run and which sea they reach.
    /// </summary>
    public sealed class BasinMap
    {
        /// <summary>Bump when the saved layout or the sampling changes, so older saved maps are rebuilt.</summary>
        public const int FormatVersion = 1;

        private const int CellSizeStep = 512;

        public PlanningGrid Grid { get; }
        public string Key { get; }
        public double BuildSeconds { get; private set; }
        public bool LoadedFromSave { get; private set; }

        private BasinMap(PlanningGrid grid, string key)
        {
            Grid = grid;
            Key = key;
        }

        /// <summary>Cell size giving at most <paramref name="maxCellsPerSide"/> cells across the world, in whole map regions.</summary>
        public static int ChooseCellSize(int mapSizeX, int mapSizeZ, int maxCellsPerSide)
        {
            int largest = Math.Max(mapSizeX, mapSizeZ);
            int raw = (int)Math.Ceiling(largest / (double)Math.Max(16, maxCellsPerSide));
            return Math.Max(CellSizeStep, (raw + CellSizeStep - 1) / CellSizeStep * CellSizeStep);
        }

        public static string KeyFor(VanillaWorldgenSettings settings, int cellSize)
        {
            return $"{FormatVersion}:{settings.Seed}:{settings.MapSizeX}x{settings.MapSizeY}x{settings.MapSizeZ}:{cellSize}";
        }

        public static BasinMap Build(TerrainSampler sampler, int cellSize, int threads, CancellationToken cancel)
        {
            VanillaWorldgenSettings settings = sampler.Settings;
            var watch = Stopwatch.StartNew();
            int width = (settings.MapSizeX + cellSize - 1) / cellSize;
            int height = (settings.MapSizeZ + cellSize - 1) / cellSize;
            var grid = new PlanningGrid(0, 0, cellSize, width, height);
            grid.Sample(sampler, false, threads, cancel);
            grid.Route(true);
            return new BasinMap(grid, KeyFor(settings, cellSize))
            {
                BuildSeconds = watch.Elapsed.TotalSeconds,
            };
        }

        public byte[] Serialize()
        {
            using var output = new MemoryStream();
            using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, true))
            using (var writer = new BinaryWriter(deflate))
            {
                writer.Write(Key);
                writer.Write(Grid.CellSize);
                writer.Write(Grid.Width);
                writer.Write(Grid.Height);
                writer.Write(BuildSeconds);
                for (int i = 0; i < Grid.Heights.Length; i++)
                {
                    writer.Write((short)Grid.Heights[i]);
                    writer.Write(Grid.Rain[i]);
                    writer.Write(Grid.Sea[i]);
                }
            }

            return output.ToArray();
        }

        /// <summary>The saved map, or null when there is none or it was made for other settings.</summary>
        public static BasinMap Deserialize(byte[] data, string expectedKey)
        {
            if (data == null || data.Length == 0)
            {
                return null;
            }

            using var input = new MemoryStream(data);
            using var deflate = new DeflateStream(input, CompressionMode.Decompress);
            using var reader = new BinaryReader(deflate);
            string key = reader.ReadString();
            if (key != expectedKey)
            {
                return null;
            }

            int cellSize = reader.ReadInt32();
            int width = reader.ReadInt32();
            int height = reader.ReadInt32();
            double buildSeconds = reader.ReadDouble();
            var grid = new PlanningGrid(0, 0, cellSize, width, height);
            for (int i = 0; i < width * height; i++)
            {
                grid.Heights[i] = reader.ReadInt16();
                grid.Rain[i] = reader.ReadByte();
                grid.Sea[i] = reader.ReadBoolean();
            }

            grid.Route(true);
            return new BasinMap(grid, key)
            {
                BuildSeconds = buildSeconds,
                LoadedFromSave = true,
            };
        }
    }
}
