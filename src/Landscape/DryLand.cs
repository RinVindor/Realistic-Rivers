using System;
using System.Collections.Concurrent;
using RealisticRivers.Core;

namespace RealisticRivers.Landscape
{
    /// <summary>
    /// Dry land's landforms at a block column, laid on the simulated land as it is fitted to the world (see
    /// <see cref="Aridity"/>): on flat-lying rock the height is stepped into cliffs and benches (<see cref="Mesas"/>),
    /// less towards valley floors, where streams keep their beds graded through the steps; dunes stand on sand seas
    /// (<see cref="Dunes"/>), away from streams and water; and the floors of closed basins (<see cref="Basins"/>) are
    /// playas and salt flats.
    /// </summary>
    public sealed class DryLand
    {
        /// <summary>Blocks below the surface down to which stepped land's rock is laid in its layers.</summary>
        public const int StrataReach = 48;

        /// <summary>
        /// As <see cref="StrataReach"/>, where only beds are laid (see <see cref="RockLayers.IsBedded"/>): down to sea level or
        /// the old rock. Beds keep their levels, so their lower edge must not follow the ground.
        /// </summary>
        public const int WholeDepth = 4095;

        /// <summary>Spacing, in blocks, of the points sand supply is worked out at (see <see cref="SandSupply"/>).</summary>
        public const int SandCell = 256;

        /// <summary>Height, in simulated blocks, above a closed basin's flat level up to which ground is still its floor.</summary>
        public const double FloorTolerance = 0.12;

        /// <summary>Weight of the steps from which a column counts as stepped land (and its rock is laid in layers).</summary>
        public const double SteppedWeight = 0.3;

        /// <summary>Height, in simulated blocks, above a closed basin's flat floor over which its sides come to hold all their sand.</summary>
        private const double BasinSandRise = 3;

        private readonly LandscapeWorld world;
        private readonly Func<double, double> fit;
        private readonly RockLayers rocks;
        private readonly int seed;
        private readonly ConcurrentDictionary<long, float> sandPoints = new ConcurrentDictionary<long, float>();

        /// <param name="world">The simulated land; must have an <see cref="LandscapeWorld.Aridity"/>.</param>
        /// <param name="seed">World seed.</param>
        /// <param name="verticalScale">World height / 256.</param>
        /// <param name="fit">Simulated height above sea level to world blocks above sea level, as the land is fitted.</param>
        /// <param name="rocks">The rock under the land, so only its beds are stepped; null on worlds before 0.9.98, which are stepped whatever the rock.</param>
        public DryLand(LandscapeWorld world, int seed, double verticalScale, Func<double, double> fit, RockLayers rocks = null)
        {
            this.rocks = rocks;
            this.world = world ?? throw new ArgumentNullException(nameof(world));
            if (world.Aridity == null)
            {
                throw new ArgumentException("The land has no aridity.", nameof(world));
            }

            this.fit = fit ?? throw new ArgumentNullException(nameof(fit));
            this.seed = seed;
            Mesas = new Mesas(seed, verticalScale);
            Dunes = new Dunes(seed, verticalScale);
        }

        /// <summary>The steps of flat-lying rock.</summary>
        public Mesas Mesas { get; }

        /// <summary>The dunes of the sand seas.</summary>
        public Dunes Dunes { get; }

        /// <summary>The dry landform a column is part of.</summary>
        public enum Form : byte
        {
            None,

            /// <summary>Layered rock stepped into cliffs and benches (mesas, buttes, canyon walls).</summary>
            Stepped,

            /// <summary>A dune or the sand sheet between dunes.</summary>
            Dune,

            /// <summary>The dry floor of a closed basin.</summary>
            Playa,

            /// <summary>A closed basin's salt lake.</summary>
            SaltLake,
        }

        /// <summary>What dry land does to a column.</summary>
        public struct Column
        {
            /// <summary>The column's height in world blocks above sea level, with the dry landforms.</summary>
            public double Height;

            /// <summary>The part of a closed basin the column lies in.</summary>
            public Basins.Part Basin;

            /// <summary>What lies on top: sand on dunes, a pale crust on basin floors.</summary>
            public Shores.Material Material;

            /// <summary>How deep, in blocks, the column's rock is laid in the layers of <see cref="Landscape.Mesas"/> (0 where it is not).</summary>
            public int StrataDepth;

            /// <summary>Height of a dune's sand on the column, in world blocks.</summary>
            public double Sand;

            /// <summary>The dry landform the column is part of (salt lakes are reported by the caller, which knows the water).</summary>
            public Form Form;

            /// <summary>How much the column is stepped, 0 to 1.</summary>
            public double StepWeight;
        }

        /// <summary>
        /// The dry landforms at a column.
        /// </summary>
        /// <param name="x">Block x.</param>
        /// <param name="z">Block z.</param>
        /// <param name="ground">The land's simulated height (see <see cref="LandscapeWorld.Shaped"/>).</param>
        /// <param name="lake">The simulated lake surface over it.</param>
        /// <param name="relief">Height above the floor of the valley that shaped it, in simulated blocks.</param>
        /// <param name="fitted">The column's height so far, in world blocks above sea level.</param>
        /// <param name="roughness">The block-scale roughness already in <paramref name="fitted"/>, in blocks: steps are laid on the land without it, so cliffs run along the land's smooth contours instead of fraying, and only a little of it is kept on benches.</param>
        /// <param name="aboveWater">
        /// The ground's height above the water it drains to (see <see cref="ValleyNetwork.WaterBelow"/>), in simulated blocks:
        /// steps and dunes then fade towards streams without a break. Not a number on worlds before 0.9.88: there
        /// they end at the edge of the valley's sides, where <paramref name="relief"/> jumps, and can leave a sheer wall.
        /// </param>
        public Column At(double x, double z, double ground, double lake, double relief, double fitted, double roughness = 0, double aboveWater = double.NaN)
        {
            Column result;
            bool seamless = !double.IsNaN(aboveWater);
            double aboveStream = seamless ? aboveWater : relief;
            double sand = 1;
            (Basins.Part part, double basinFloor) = world.BasinWithFloorAt(x, z);
            result = new Column { Height = fitted, Basin = part };
            if (part != Basins.Part.None)
            {
                // The basin's floor is the ground at or below its flat level (the cells' parts are only to the nearest
                // cell); under the salt lake the floor keeps the land's own ground, and the flat above the water is salt.
                // Above the floor the basin's sides are dry land like any other (their parts are only to the nearest
                // cell, so they must not change the land's forms, or the cells' outline shows).
                bool onFloor = ground <= basinFloor + FloorTolerance;
                result.Basin = onFloor ? (lake > ground + 0.01 ? Basins.Part.Lake : Basins.Part.Playa) : Basins.Part.Slope;
                if (onFloor)
                {
                    if (lake <= ground + 0.01)
                    {
                        result.Form = Form.Playa;
                        result.Material = Shores.Material.Playa;
                    }

                    return result;
                }

                if (seamless)
                {
                    sand = Smooth((ground - basinFloor - FloorTolerance) / BasinSandRise);
                }
            }

            if (lake > ground + 0.01)
            {
                return result;
            }

            double mesa = world.Aridity.MesaShareAt(x, z);
            if (mesa > 0 && rocks != null)
            {
                mesa *= rocks.BedsAt((int)Math.Floor(x), (int)Math.Floor(z), fitted - roughness);
            }

            (double sandLeft, double outside) = seamless ? world.ValleyEdgeAt(x, z) : (0, 0);
            double weight = mesa * Math.Max(Smooth((aboveStream - 0.8) / 2.5), outside);
            if (weight > 0)
            {
                // Full steps from a few blocks above a valley's floor; the floor itself, which the stream keeps graded, stays.
                double smooth = fitted - roughness;
                double stepped = Mesas.Terrace(smooth + weight * Mesas.RemnantAt(x, z), x, z) + 0.35 * roughness;
                double height = fitted + weight * (stepped - fitted);
                if (seamless || relief < ValleyNetwork.OpenRelief)
                {
                    // Never below the valley's floor beside it.
                    double floor = fit(Math.Max(0, ground - aboveStream));
                    height = Math.Max(height, floor + Math.Min(1, fitted - floor));
                }

                if (part != Basins.Part.None)
                {
                    // Steps on a basin's sides stay above its floor, or they would open dry pits below the salt lake.
                    height = Math.Max(height, fit(basinFloor + FloorTolerance) + 1);
                }

                result.Height = height;
                result.StepWeight = weight;
                if (weight > SteppedWeight)
                {
                    result.StrataDepth = rocks == null ? StrataReach : WholeDepth;
                    result.Form = Form.Stepped;
                }
            }

            double supply = sand * SandSupply(x, z);
            if (supply > Dunes.SheetSupply)
            {
                // Streams' floods sweep their floors clear of dunes; little sand stays on stepped rock.
                supply *= seamless ? sandLeft : SandLeftInValley(x, z);

                // In seamless worlds a valley in stepped country holds no more sand than the land around it.
                supply *= 1 - 0.8 * Math.Min(1, seamless ? mesa : weight);
                if (supply > Dunes.SheetSupply)
                {
                    Dunes.Column dune = Dunes.At(x, z, supply);
                    result.Height += dune.Raise;
                    result.Sand = dune.Raise;
                    if (dune.Sand)
                    {
                        result.Material = Shores.Material.Sand;
                        result.Form = Form.Dune;
                        result.StrataDepth = 0;
                    }
                }
            }

            return result;
        }

        /// <summary>Share of the sand streams leave on worlds before 0.9.88, which know a stream only as far as its valley reaches.</summary>
        private double SandLeftInValley(double x, double z)
        {
            (double distance, double area) = world.Valleys ? world.StreamAt(x, z) : (double.MaxValue, 0);
            return area > ValleyNetwork.SweepingAreaKm2 ? Smooth((distance - ValleyNetwork.SweptGap(area)) / ValleyNetwork.SweptEdge) : 1;
        }

        /// <summary>
        /// How much sand lies at a block position, 0 to 1 (see <see cref="Landscape.Dunes"/>): sand seas gather on gentle
        /// ground of dry land, hot deserts most; slow noise sets where the seas lie, so not all of dry land is sand. Read
        /// between points <see cref="SandCell"/> apart.
        /// </summary>
        public double SandSupply(double x, double z)
        {
            double fx = x / SandCell;
            double fz = z / SandCell;
            int x0 = (int)Math.Floor(fx);
            int z0 = (int)Math.Floor(fz);
            double tx = fx - x0;
            double tz = fz - z0;
            double top = SandPoint(x0, z0) * (1 - tx) + SandPoint(x0 + 1, z0) * tx;
            double bottom = SandPoint(x0, z0 + 1) * (1 - tx) + SandPoint(x0 + 1, z0 + 1) * tx;
            return top * (1 - tz) + bottom * tz;
        }

        private float SandPoint(int cx, int cz)
        {
            long key = CellKey.Of(cx, cz);
            if (sandPoints.TryGetValue(key, out float value))
            {
                return value;
            }

            double bx = (double)cx * SandCell;
            double bz = (double)cz * SandCell;
            Aridity aridity = world.Aridity;
            double dry = Smooth((aridity.DrynessAt(bx, bz) - 0.55) / 0.25);
            double erg = dry <= 0 ? 0 : Smooth((ValueNoise.Sample(seed + 1531, bx, bz, 14000) - 0.42) / 0.2);
            double supply = 0;
            if (erg > 0)
            {
                double warmth = 0.4 + 0.6 * Smooth((aridity.TemperatureAt(bx, bz) - 2) / 14);
                (double here, double lake, _) = world.Shaped(bx, bz);
                double steepest = 0;
                const double Reach = 128;
                for (int k = 0; k < 4; k++)
                {
                    double ox = k == 0 ? Reach : k == 1 ? -Reach : 0;
                    double oz = k == 2 ? Reach : k == 3 ? -Reach : 0;
                    steepest = Math.Max(steepest, Math.Abs(world.Shaped(bx + ox, bz + oz).Ground - here) / Reach);
                }

                double gentle = Smooth((0.06 - steepest) / 0.04);
                supply = here > 0.5 && lake <= here + 0.01 ? dry * erg * warmth * gentle : 0;
            }

            value = (float)supply;
            return sandPoints.GetOrAdd(key, value);
        }

        private static double Smooth(double t)
        {
            t = Math.Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }
    }
}
