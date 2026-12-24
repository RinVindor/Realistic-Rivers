using System;
using System.Collections.Generic;
using RealisticRivers.Core;

namespace RealisticRivers.Planner
{
    /// <summary>A tile's plan while river landforms are added to it (see <see cref="RiverForms"/>).</summary>
    internal sealed class RiverFormDraft
    {
        private const int BucketSize = 64;

        private readonly RiverTile tile;
        private readonly IGround ground;
        private readonly RiverPoint[] points;
        private readonly bool[] taken;
        private readonly List<(RiverPoint[] Points, ChainForm Form)> added = new List<(RiverPoint[] Points, ChainForm Form)>();
        private readonly List<RiverForm> forms = new List<RiverForm>();
        private readonly Dictionary<(int X, int Z), List<RiverPoint>> buckets = new Dictionary<(int X, int Z), List<RiverPoint>>();
        private double widest;

        public RiverFormDraft(RiverTile tile, IGround ground, WorldRiverSettings world, int seed)
        {
            this.tile = tile;
            this.ground = ground;
            World = world;
            Seed = seed;
            points = new RiverPoint[tile.PointCount];
            taken = new bool[tile.PointCount];
            for (int p = 0; p < points.Length; p++)
            {
                points[p] = tile.Point(p);
                Remember(points[p]);
            }
        }

        public WorldRiverSettings World { get; }

        public int Seed { get; }

        /// <summary>First and one past the last point of every river's own course (delta branches are left alone).</summary>
        public IEnumerable<(int Start, int End)> Courses()
        {
            for (int chain = 0; chain < tile.ChainCount; chain++)
            {
                if (!tile.ChainIsDistributary[chain])
                {
                    yield return (tile.ChainStart[chain], tile.ChainEnd(chain));
                }
            }
        }

        /// <summary>A planned point, to read or change in place.</summary>
        public ref RiverPoint this[int point] => ref points[point];

        /// <summary>Whether a point may be changed: on land, inside the tile away from its edges, and not part of a landform yet.</summary>
        public bool Free(int point)
        {
            return !taken[point] && !tile.InWater(point) && Inside(points[point].X, points[point].Z);
        }

        public bool Inside(double x, double z)
        {
            return x >= tile.OriginX + RiverForms.EdgeMargin && z >= tile.OriginZ + RiverForms.EdgeMargin
                && x < tile.OriginX + tile.Size - RiverForms.EdgeMargin && z < tile.OriginZ + tile.Size - RiverForms.EdgeMargin;
        }

        /// <summary>Marks points as part of a landform, so no other is laid on them.</summary>
        public void Take(int from, int to)
        {
            for (int p = from; p <= to; p++)
            {
                taken[p] = true;
            }
        }

        public void AddForm(RiverForm form)
        {
            forms.Add(form);
        }

        public void AddChain(RiverPoint[] line, ChainForm form)
        {
            added.Add((line, form));
            foreach (RiverPoint point in line)
            {
                Remember(point);
            }
        }

        /// <summary>
        /// Height of the ground at a position over a water level, or null where a lake or the sea lies there. The ground is
        /// the one rivers are planned on.
        /// </summary>
        public int? Above(double x, double z, int waterY)
        {
            GroundColumn column = ground.At((int)Math.Floor(x), (int)Math.Floor(z));
            int height = ErosionShift.NewSurface(column.Height, tile.Grid.CutAt(Math.Floor(x) + 0.5, Math.Floor(z) + 0.5), tile.SeaLevel);
            return column.InLake || column.Closed || height < tile.SeaLevel - 1 ? null : height - waterY;
        }

        /// <summary>Distance from a position to the edge of the nearest channel within <see cref="BucketSize"/> blocks of it, or infinity.</summary>
        public double ToChannel(double x, double z)
        {
            double nearest = double.PositiveInfinity;
            int reach = (int)Math.Ceiling((widest + BucketSize) / BucketSize);
            (int cx, int cz) = Bucket(x, z);
            for (int bz = cz - reach; bz <= cz + reach; bz++)
            {
                for (int bx = cx - reach; bx <= cx + reach; bx++)
                {
                    if (!buckets.TryGetValue((bx, bz), out List<RiverPoint> near))
                    {
                        continue;
                    }

                    foreach (RiverPoint point in near)
                    {
                        double dx = point.X - x;
                        double dz = point.Z - z;
                        nearest = Math.Min(nearest, Math.Sqrt(dx * dx + dz * dz) - point.HalfWidth);
                    }
                }
            }

            return nearest;
        }

        /// <summary>Unit vector of the flow at a point of a course, over a few points either way.</summary>
        public (double X, double Z) Flow(int point, int start, int end, int reach)
        {
            RiverPoint before = points[Math.Max(start, point - reach)];
            RiverPoint after = points[Math.Min(end - 1, point + reach)];
            double dx = after.X - before.X;
            double dz = after.Z - before.Z;
            double length = Math.Sqrt(dx * dx + dz * dz);
            return length > 0 ? (dx / length, dz / length) : (1, 0);
        }

        /// <summary>A number from 0 to 1 that belongs to a place, whichever way the tile was planned.</summary>
        public double Chance(int salt, double x, double z)
        {
            return ValueNoise.Hash(Seed + salt, (int)Math.Floor(x), (int)Math.Floor(z));
        }

        /// <summary>Registers a point, or a wider spot, for <see cref="ToChannel"/>.</summary>
        public void Remember(RiverPoint point)
        {
            (int X, int Z) key = Bucket(point.X, point.Z);
            if (!buckets.TryGetValue(key, out List<RiverPoint> list))
            {
                list = new List<RiverPoint>();
                buckets[key] = list;
            }

            list.Add(point);
            widest = Math.Max(widest, point.HalfWidth);
        }

        /// <summary>The tile with everything added.</summary>
        public RiverTile Finish()
        {
            if (forms.Count == 0)
            {
                return tile;
            }

            var builder = new RiverTileBuilder { SeaLevel = tile.SeaLevel };
            builder.Mouths.AddRange(tile.Mouths);
            builder.Points.AddRange(points);
            builder.ChainStart.AddRange(tile.ChainStart);
            builder.ChainIsDistributary.AddRange(tile.ChainIsDistributary);
            foreach ((RiverPoint[] line, ChainForm form) in added)
            {
                while (builder.ChainForms.Count < builder.ChainStart.Count)
                {
                    builder.ChainForms.Add(ChainForm.Course);
                }

                builder.ChainStart.Add(builder.Points.Count);
                builder.ChainIsDistributary.Add(false);
                builder.ChainForms.Add(form);
                builder.Points.AddRange(line);
            }

            builder.Forms.AddRange(forms);
            return new RiverTile(tile.TileX, tile.TileZ, tile.Size, tile.Grid, builder)
            {
                BuildSeconds = tile.BuildSeconds,
                StitchSummary = tile.StitchSummary,
            };
        }

        private static (int X, int Z) Bucket(double x, double z)
        {
            return ((int)Math.Floor(x / BucketSize), (int)Math.Floor(z / BucketSize));
        }
    }
}
