using System;
using RealisticRivers.Core;

namespace RealisticRivers.Planner
{
    /// <summary>Draws a planned tile: relief of its routing grid, the planned rivers at their width, and the tile edge.</summary>
    public static class RiverTileImage
    {
        public static TerrainMapImage Render(RiverTile tile, int seaLevel, int mapHeight, int pixelsPerCell)
        {
            PlanningGrid grid = tile.Grid;
            TerrainMapImage image = TerrainMapImage.Render(grid.Width, grid.Height, grid.Heights, grid.Sea, grid.Receivers, grid.DrainageKm2,
                double.MaxValue, seaLevel, mapHeight, grid.CellSize, pixelsPerCell);

            double blocksPerPixel = (double)grid.CellSize / pixelsPerCell;
            for (int chain = 0; chain < tile.ChainCount; chain++)
            {
                int end = tile.ChainEnd(chain);
                for (int start = tile.ChainStart[chain]; start < end - 1; start++)
                {
                    int thickness = Math.Max(1, (int)Math.Round(tile.HalfWidth[start] * 2 / blocksPerPixel));
                    image.Segment(GridX(grid, tile.X[start]), GridZ(grid, tile.Z[start]), GridX(grid, tile.X[start + 1]), GridZ(grid, tile.Z[start + 1]), thickness, 20, 60, 230);
                }
            }

            image.Outline(GridX(grid, tile.OriginX), GridZ(grid, tile.OriginZ), GridX(grid, tile.OriginX + tile.Size), GridZ(grid, tile.OriginZ + tile.Size), 250, 250, 250);
            return image;
        }

        public static double GridX(PlanningGrid grid, double blockX)
        {
            return (blockX - grid.OriginX) / grid.CellSize;
        }

        public static double GridZ(PlanningGrid grid, double blockZ)
        {
            return (blockZ - grid.OriginZ) / grid.CellSize;
        }
    }
}
