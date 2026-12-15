using System;
using System.Threading;
using System.Threading.Tasks;
using RealisticRivers.Core;
using RealisticRivers.Vanilla;

namespace RealisticRivers.Planner
{
    /// <summary>
    /// A square-celled grid laid over the world, sampled from predicted vanilla terrain, with flow routed to the
    /// sea and drainage area summed downstream.
    /// </summary>
    public sealed class PlanningGrid
    {
        public int OriginX { get; }
        public int OriginZ { get; }
        public int CellSize { get; }
        public int Width { get; }
        public int Height { get; }

        /// <summary>Predicted surface height of each cell's sample column.</summary>
        public float[] Heights { get; }

        /// <summary>Cells that are open sea (salt water) in vanilla terrain.</summary>
        public bool[] Sea { get; }

        /// <summary>Vanilla rainfall, 0 to 255.</summary>
        public byte[] Rain { get; }

        public int[] Receivers { get; private set; }
        public float[] FilledHeights { get; private set; }

        /// <summary>Upstream drainage area in km².</summary>
        public double[] DrainageKm2 { get; private set; }

        /// <summary>Upstream drainage area in km², weighted by rainfall (what river size is computed from).</summary>
        public double[] WetDrainageKm2 { get; private set; }

        public PlanningGrid(int originX, int originZ, int cellSize, int width, int height)
        {
            OriginX = originX;
            OriginZ = originZ;
            CellSize = cellSize;
            Width = width;
            Height = height;
            Heights = new float[width * height];
            Sea = new bool[width * height];
            Rain = new byte[width * height];
        }

        public double CellAreaKm2 => (double)CellSize * CellSize / 1_000_000.0;

        /// <summary>Block x, z of a cell's sample column (its centre).</summary>
        public (int X, int Z) SamplePoint(int cellX, int cellZ)
        {
            return (OriginX + cellX * CellSize + CellSize / 2, OriginZ + cellZ * CellSize + CellSize / 2);
        }

        /// <summary>Cell index containing a block position, or -1 outside the grid.</summary>
        public int CellAt(double blockX, double blockZ)
        {
            int cellX = (int)Math.Floor((blockX - OriginX) / CellSize);
            int cellZ = (int)Math.Floor((blockZ - OriginZ) / CellSize);
            if (cellX < 0 || cellZ < 0 || cellX >= Width || cellZ >= Height)
            {
                return -1;
            }

            return cellZ * Width + cellX;
        }

        /// <summary>Samples every cell, in parallel; each thread uses its own set of vanilla generators.</summary>
        public void Sample(TerrainSampler sampler, bool exact, int threads, CancellationToken cancel)
        {
            using var noiseSets = new ThreadLocal<WorldgenNoiseSet>(() => new WorldgenNoiseSet(sampler.Settings));
            int seaLevel = sampler.Settings.SeaLevel;
            var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, threads), CancellationToken = cancel };
            Parallel.For(0, Height, options, cellZ =>
            {
                WorldgenNoiseSet noise = noiseSets.Value;
                for (int cellX = 0; cellX < Width; cellX++)
                {
                    (int x, int z) = SamplePoint(cellX, cellZ);
                    ColumnEstimate column = exact ? sampler.ExactColumn(noise, x, z) : sampler.CoarseColumn(noise, x, z);
                    int cell = cellZ * Width + cellX;
                    Heights[cell] = column.SurfaceY;
                    Sea[cell] = column.SaltWater && column.SurfaceY < seaLevel - 1;
                    Rain[cell] = (byte)Math.Clamp(column.Rain, 0, 255);
                }
            });
        }

        /// <summary>Routes flow to the sea (and, when asked, off the grid edge) and sums drainage areas.</summary>
        public void Route(bool edgesAreOutlets)
        {
            FlowRouting.Route(Width, Height, Heights, Sea, edgesAreOutlets, out float[] filled, out int[] receivers, out int[] order);
            FilledHeights = filled;
            Receivers = receivers;

            double cellArea = CellAreaKm2;
            var area = new double[Heights.Length];
            var wetArea = new double[Heights.Length];
            for (int i = 0; i < area.Length; i++)
            {
                area[i] = cellArea;
                wetArea[i] = cellArea * RainWeight(Rain[i]);
            }

            DrainageKm2 = FlowRouting.Accumulate(receivers, order, area);
            WetDrainageKm2 = FlowRouting.Accumulate(receivers, order, wetArea);
        }

        /// <summary>
        /// Share of rain that becomes river flow, relative to a world-average climate. Not in the source; vanilla
        /// rainfall 0 to 255 is mapped linearly to 0 to 2 so a mid-rainfall climate counts its area once.
        /// </summary>
        public static double RainWeight(byte rain)
        {
            return rain / 127.5;
        }
    }
}
