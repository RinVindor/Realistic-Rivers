using System;

namespace RealisticRivers.Core
{
    /// <summary>Draws a planning grid as a shaded relief map with sea, rivers and a marker.</summary>
    public sealed class TerrainMapImage
    {
        public int Width { get; }
        public int Height { get; }
        public byte[] Rgb { get; }

        private readonly int pixelsPerCell;

        private TerrainMapImage(int width, int height, int pixelsPerCell)
        {
            Width = width;
            Height = height;
            this.pixelsPerCell = pixelsPerCell;
            Rgb = new byte[width * height * 3];
        }

        /// <param name="heights">Cell heights in blocks.</param>
        /// <param name="isSea">Cells that are open sea.</param>
        /// <param name="receivers">Cell each cell drains into, from <see cref="FlowRouting.Route"/>.</param>
        /// <param name="drainageKm2">Upstream drainage area of each cell.</param>
        /// <param name="minRiverKm2">Smallest drainage area drawn as a river.</param>
        /// <param name="cellSizeBlocks">Cell size, used to shade slopes in true proportion.</param>
        public static TerrainMapImage Render(int gridWidth, int gridHeight, float[] heights, bool[] isSea, int[] receivers, double[] drainageKm2, double minRiverKm2, int seaLevel, int mapHeight, double cellSizeBlocks, int pixelsPerCell)
        {
            var image = new TerrainMapImage(gridWidth * pixelsPerCell, gridHeight * pixelsPerCell, pixelsPerCell);
            for (int z = 0; z < gridHeight; z++)
            {
                for (int x = 0; x < gridWidth; x++)
                {
                    image.FillCell(x, z, CellColour(heights, isSea, gridWidth, gridHeight, x, z, seaLevel, mapHeight, cellSizeBlocks));
                }
            }

            double maxArea = 0;
            for (int i = 0; i < drainageKm2.Length; i++)
            {
                if (!isSea[i])
                {
                    maxArea = Math.Max(maxArea, drainageKm2[i]);
                }
            }

            for (int cell = 0; cell < receivers.Length; cell++)
            {
                int receiver = receivers[cell];
                if (receiver == FlowRouting.NoReceiver || isSea[cell] || drainageKm2[cell] < minRiverKm2)
                {
                    continue;
                }

                double strength = maxArea > minRiverKm2 ? Math.Log(drainageKm2[cell] / minRiverKm2) / Math.Log(maxArea / minRiverKm2) : 1.0;
                int thickness = 1 + (int)(strength * pixelsPerCell * 1.5);
                byte shade = (byte)(200 - 120 * Math.Clamp(strength, 0, 1));
                image.Line(cell % gridWidth, cell / gridWidth, receiver % gridWidth, receiver / gridWidth, thickness, (byte)(shade / 4), (byte)(shade / 2 + 40), 255);
            }

            return image;
        }

        /// <summary>Draws a red cross centred on a grid position.</summary>
        public void Marker(double gridX, double gridZ)
        {
            int centreX = (int)(gridX * pixelsPerCell);
            int centreZ = (int)(gridZ * pixelsPerCell);
            int arm = Math.Max(6, pixelsPerCell * 4);
            for (int d = -arm; d <= arm; d++)
            {
                for (int t = -1; t <= 1; t++)
                {
                    SetPixel(centreX + d, centreZ + t, 230, 20, 20);
                    SetPixel(centreX + t, centreZ + d, 230, 20, 20);
                }
            }
        }

        /// <summary>Draws a straight line between two grid positions (fractions of a cell allowed).</summary>
        public void Segment(double fromGridX, double fromGridZ, double toGridX, double toGridZ, int thickness, byte r, byte g, byte b)
        {
            double startX = fromGridX * pixelsPerCell;
            double startZ = fromGridZ * pixelsPerCell;
            double endX = toGridX * pixelsPerCell;
            double endZ = toGridZ * pixelsPerCell;
            int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(endX - startX), Math.Abs(endZ - startZ))));
            int reach = Math.Max(0, thickness / 2);
            for (int step = 0; step <= steps; step++)
            {
                double t = (double)step / steps;
                int px = (int)(startX + (endX - startX) * t);
                int pz = (int)(startZ + (endZ - startZ) * t);
                for (int dz = -reach; dz <= reach; dz++)
                {
                    for (int dx = -reach; dx <= reach; dx++)
                    {
                        SetPixel(px + dx, pz + dz, r, g, b);
                    }
                }
            }
        }

        /// <summary>Draws the outline of a rectangle given in grid positions.</summary>
        public void Outline(double minGridX, double minGridZ, double maxGridX, double maxGridZ, byte r, byte g, byte b)
        {
            Segment(minGridX, minGridZ, maxGridX, minGridZ, 1, r, g, b);
            Segment(maxGridX, minGridZ, maxGridX, maxGridZ, 1, r, g, b);
            Segment(maxGridX, maxGridZ, minGridX, maxGridZ, 1, r, g, b);
            Segment(minGridX, maxGridZ, minGridX, minGridZ, 1, r, g, b);
        }

        private static (byte, byte, byte) CellColour(float[] heights, bool[] isSea, int gridWidth, int gridHeight, int x, int z, int seaLevel, int mapHeight, double cellSizeBlocks)
        {
            int cell = z * gridWidth + x;
            float h = heights[cell];
            if (isSea[cell])
            {
                double depth = Math.Clamp((seaLevel - h) / 60.0, 0, 1);
                return ((byte)(40 - 25 * depth), (byte)(90 - 50 * depth), (byte)(170 - 60 * depth));
            }

            int west = z * gridWidth + Math.Max(0, x - 1);
            int north = Math.Max(0, z - 1) * gridWidth + x;
            double slopeX = (h - heights[west]) / cellSizeBlocks;
            double slopeZ = (h - heights[north]) / cellSizeBlocks;
            double shade = Math.Clamp(1.0 + (slopeX + slopeZ) * 8.0, 0.55, 1.35);

            double relative = Math.Clamp((h - seaLevel) / Math.Max(1.0, mapHeight - seaLevel - 20), 0, 1);
            double r;
            double g;
            double b;
            if (h < seaLevel)
            {
                r = 120;
                g = 150;
                b = 120;
            }
            else if (relative < 0.35)
            {
                double t = relative / 0.35;
                r = 90 + 80 * t;
                g = 140 + 30 * t;
                b = 70 + 20 * t;
            }
            else if (relative < 0.7)
            {
                double t = (relative - 0.35) / 0.35;
                r = 170 - 30 * t;
                g = 170 - 60 * t;
                b = 90 - 10 * t;
            }
            else
            {
                double t = (relative - 0.7) / 0.3;
                r = 140 + 100 * t;
                g = 110 + 130 * t;
                b = 80 + 160 * t;
            }

            return (Channel(r * shade), Channel(g * shade), Channel(b * shade));
        }

        private static byte Channel(double value)
        {
            return (byte)Math.Clamp(value, 0, 255);
        }

        private void FillCell(int gridX, int gridZ, (byte R, byte G, byte B) colour)
        {
            for (int dz = 0; dz < pixelsPerCell; dz++)
            {
                for (int dx = 0; dx < pixelsPerCell; dx++)
                {
                    SetPixel(gridX * pixelsPerCell + dx, gridZ * pixelsPerCell + dz, colour.R, colour.G, colour.B);
                }
            }
        }

        private void Line(int fromX, int fromZ, int toX, int toZ, int thickness, byte r, byte g, byte b)
        {
            double half = pixelsPerCell / 2.0;
            double startX = fromX * pixelsPerCell + half;
            double startZ = fromZ * pixelsPerCell + half;
            double endX = toX * pixelsPerCell + half;
            double endZ = toZ * pixelsPerCell + half;
            int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(endX - startX), Math.Abs(endZ - startZ))));
            int reach = thickness / 2;
            for (int step = 0; step <= steps; step++)
            {
                double t = (double)step / steps;
                int px = (int)(startX + (endX - startX) * t);
                int pz = (int)(startZ + (endZ - startZ) * t);
                for (int dz = -reach; dz <= reach; dz++)
                {
                    for (int dx = -reach; dx <= reach; dx++)
                    {
                        SetPixel(px + dx, pz + dz, r, g, b);
                    }
                }
            }
        }

        private void SetPixel(int x, int z, byte r, byte g, byte b)
        {
            if (x < 0 || z < 0 || x >= Width || z >= Height)
            {
                return;
            }

            int index = (z * Width + x) * 3;
            Rgb[index] = r;
            Rgb[index + 1] = g;
            Rgb[index + 2] = b;
        }
    }
}
