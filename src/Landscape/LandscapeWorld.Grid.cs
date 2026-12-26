using System;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <content>One simulated square and how it is read.</content>
    public sealed partial class LandscapeWorld
    {
        /// <summary>One simulated square: heights (and lake surfaces) at cell corners, read with smooth interpolation.</summary>
        private sealed class Grid
        {
            private readonly Retried<ValleyNetwork> valleys;

            public Grid(int size, double originX, double originZ, float[] heights, float[] filled, int seed, float[] fjords = null, float[] alluvium = null, float[] ice = null, float[] forms = null, float[] basins = null, float[] dryness = null, float[] basinFloors = null, bool levelShores = false)
            {
                Basins = basins;
                BasinFloors = basinFloors;
                bool[] sinks = null;
                if (basins != null)
                {
                    sinks = new bool[basins.Length];
                    for (int i = 0; i < basins.Length; i++)
                    {
                        sinks[i] = basins[i] >= (float)Landscape.Basins.Part.Playa;
                    }
                }

                Ice = ice;
                Forms = forms;
                Fjords = fjords;
                Alluvium = alluvium;
                Size = size;
                OriginX = originX;
                OriginZ = originZ;
                Heights = heights;
                Filled = filled;
                valleys = new Retried<ValleyNetwork>(() => ValleyNetwork.Build(size, TileCell, heights, filled, SeaFloor, (x, z) => Smooth(heights, x, z), originX, originZ, seed, alluvium, dryness, sinks, levelShores));
            }

            /// <summary>The square's streams, traced on first use (tiles only: wide windows are never shaped).</summary>
            public ValleyNetwork Valleys => valleys.Value;

            public int Size { get; }

            public double OriginX { get; }

            public double OriginZ { get; }

            public float[] Heights { get; }

            public float[] Filled { get; }

            /// <summary>
            /// The highest lake level among the corners of the cell holding a point (corners whose filled level stands at
            /// least <see cref="LakeDepth"/> over their ground), or negative infinity where none holds a lake.
            /// </summary>
            public double LakeLevel(double x, double z)
            {
                if (Filled == null)
                {
                    return double.NegativeInfinity;
                }

                x = Math.Clamp(x, 0, Size - 1.0001);
                z = Math.Clamp(z, 0, Size - 1.0001);
                int x0 = (int)x;
                int z0 = (int)z;
                double level = double.NegativeInfinity;
                for (int dz = 0; dz <= 1; dz++)
                {
                    for (int dx = 0; dx <= 1; dx++)
                    {
                        int i = (z0 + dz) * Size + x0 + dx;
                        if (Filled[i] > Heights[i] + LakeDepth)
                        {
                            level = Math.Max(level, Filled[i]);
                        }
                    }
                }

                return level;
            }

            /// <summary>
            /// The highest lake level held by any corner next to a corner of the cell holding a point: that cell's own lake,
            /// or one whose shore may run along its edge. Negative infinity where there is none.
            /// </summary>
            public double LakeLevelNearby(double x, double z)
            {
                if (Filled == null)
                {
                    return double.NegativeInfinity;
                }

                int x0 = (int)Math.Clamp(x, 0, Size - 1.0001);
                int z0 = (int)Math.Clamp(z, 0, Size - 1.0001);
                double level = double.NegativeInfinity;
                for (int cz = Math.Max(0, z0 - 1); cz <= Math.Min(Size - 1, z0 + 2); cz++)
                {
                    for (int cx = Math.Max(0, x0 - 1); cx <= Math.Min(Size - 1, x0 + 2); cx++)
                    {
                        int i = cz * Size + cx;
                        if (Filled[i] > Heights[i] + LakeDepth)
                        {
                            level = Math.Max(level, Filled[i]);
                        }
                    }
                }

                return level;
            }

            /// <summary>With glacial landforms (tiles only): the ice-age ice's thickness at each corner, in simulated blocks.</summary>
            public float[] Ice { get; }

            /// <summary>With glacial landforms (tiles only): the <see cref="GlacialLandforms.Form"/> each corner is part of.</summary>
            public float[] Forms { get; }

            /// <summary>With closed basins (tiles only): the <see cref="Landscape.Basins.Part"/> each corner is.</summary>
            public float[] Basins { get; }

            /// <summary>With closed basins (tiles only): the level of the flat floor of the basin each corner lies in.</summary>
            public float[] BasinFloors { get; }

            /// <summary>With glaciers: 1 at corners that are fjord (see <see cref="ShapedWithFjords"/>), else 0.</summary>
            public float[] Fjords { get; }

            /// <summary>With sediment: thickness of the sediment rivers laid at each corner, in blocks (tiles keep the wide layer's).</summary>
            public float[] Alluvium { get; }

            public double Linear(float[] values, double x, double z)
            {
                x = Math.Clamp(x, 0, Size - 1.0001);
                z = Math.Clamp(z, 0, Size - 1.0001);
                int x0 = (int)x;
                int z0 = (int)z;
                double fx = x - x0;
                double fz = z - z0;
                double top = values[z0 * Size + x0] * (1 - fx) + values[z0 * Size + x0 + 1] * fx;
                double bottom = values[(z0 + 1) * Size + x0] * (1 - fx) + values[(z0 + 1) * Size + x0 + 1] * fx;
                return top * (1 - fz) + bottom * fz;
            }

            /// <summary>Catmull-Rom interpolation: no visible creases along the cell lines, unlike straight lines between corners.</summary>
            public double Smooth(float[] values, double x, double z)
            {
                x = Math.Clamp(x, 1, Size - 2.0001);
                z = Math.Clamp(z, 1, Size - 2.0001);
                int x0 = (int)x;
                int z0 = (int)z;
                double fx = x - x0;
                double fz = z - z0;
                Span<double> rows = stackalloc double[4];
                for (int r = 0; r < 4; r++)
                {
                    int row = (z0 - 1 + r) * Size;
                    rows[r] = CatmullRom(values[row + x0 - 1], values[row + x0], values[row + x0 + 1], values[row + x0 + 2], fx);
                }

                return CatmullRom(rows[0], rows[1], rows[2], rows[3], fz);
            }

            private static double CatmullRom(double a, double b, double c, double d, double t)
            {
                return b + 0.5 * t * (c - a + t * (2 * a - 5 * b + 4 * c - d + t * (3 * (b - c) + d - a)));
            }
        }
    }
}
