using System;
using RealisticRivers.Core;
using RealisticRivers.Planner;

namespace RealisticRivers.Gen
{
    /// <summary>How the chunk writer treats a column's height maps and whether the column was changed at all.</summary>
    public enum ColumnChange
    {
        /// <summary>Nothing of the river reaches the column, or it is the sea the river has reached.</summary>
        None,

        /// <summary>
        /// A channel column already under a pond or lake below sea level. Its water must survive vanilla's soil pass;
        /// a pond on the river's course also has its floor cut to the channel.
        /// </summary>
        KeepPond,

        /// <summary>A lake of the mod's own land beside the river, filled up to its surface: a bank that holds it back.</summary>
        LakeBank,

        /// <summary>Channel, bank or filled pond: ground cut or raised, with or without water.</summary>
        Carve,
    }

    /// <summary>The kind of water a column holds; the chunk writer turns it into a block.</summary>
    public enum WaterKind
    {
        None,

        /// <summary>The mod's river water, flowing downstream.</summary>
        Calm,

        /// <summary>The mod's rapid river water, on reaches steeper than <see cref="ColumnOutcome.RapidsSlope"/>.</summary>
        Rapid,

        /// <summary>The mod's still river water: a lake on the river's course, or no known flow direction.</summary>
        Still,

        /// <summary>The game's own still water, for worlds with vanilla water rivers.</summary>
        VanillaStill,
    }

    /// <summary>The world's river settings the column outcome reads, gathered once per chunk.</summary>
    public struct ColumnRules
    {
        public int SeaLevel;

        /// <summary>Highest block the writer may set (two below the top of the world).</summary>
        public int TopY;

        public int Seed;

        /// <summary>A pond's edge next to a flowing channel is built up into a bank.</summary>
        public bool PondBanks;

        /// <summary>Small ponds near a flowing river are filled in column by column (not with whole-pond filling).</summary>
        public bool FillPonds;

        /// <summary>The edge of the filled band and the kept-lake line wander with noise.</summary>
        public bool FeatheredFill;

        /// <summary>Falling water hangs over steps in a channel.</summary>
        public bool Waterfalls;

        /// <summary>Ground under water near a lake shore keeps the river's flowing water.</summary>
        public bool MarshFlow;

        /// <summary>
        /// Rivers open into the ponds and lakes they run through or beside: no banks or filled ground are laid in standing
        /// water beside the channel.
        /// </summary>
        public bool OpenIntoWater;

        /// <summary>
        /// Where a river runs on across a lake's shallows to the real shore, no banks or filled ground are laid in the
        /// lake water beside its channel (worlds locked with settings version 32; <see cref="OpenIntoWater"/> covers this).
        /// </summary>
        public bool OpenLakeMouths;

        /// <summary>Own-land lakes beside the river get a bank up to their surface.</summary>
        public bool BankedLakes;

        /// <summary>
        /// The plan knows own land's lakes above sea level: where a river meets one at the lake's own level (it runs into,
        /// across or out of it), the lake's water is left as it is, with no channel cut into its floor and no bank.
        /// </summary>
        public bool RaisedLakes;

        /// <summary>
        /// A river planned under a lake above sea level (<see cref="RiverColumn.UnderLake"/>) leaves the lake alone, and a
        /// channel that clips a higher lake's edge takes the lake's water above it away.
        /// </summary>
        public bool WholeLakes;

        /// <summary>Nothing of the river goes into salt water: mouths open straight into the sea.</summary>
        public bool OpenSeaMouths;

        /// <summary>Rivers are filled with the game's still water instead of the mod's river water.</summary>
        public bool VanillaWater;

        /// <summary>A gorge's wall stands up to the water of a higher channel it touches, so the river above a fall does not spill round it.</summary>
        public bool HeldLips;

        /// <summary>A boulder needs water at least two blocks deep instead of one.</summary>
        public bool HillStreams;
    }

    /// <summary>What the chunk writer read from one column before the river changes it.</summary>
    public struct ColumnRead
    {
        public int X;
        public int Z;

        /// <summary>Top solid block, from the terrain height map.</summary>
        public int GroundY;

        /// <summary>Top block rain stops at, from the rain height map (a lake's surface where there is one).</summary>
        public int RainY;

        /// <summary>
        /// Salt water stands one block below sea level here. Only read where <see cref="ColumnOutcome.NeedsSeaCheck"/>
        /// says so; false elsewhere.
        /// </summary>
        public bool SaltAtSeaLevel;

        /// <summary>Whether a water surface at a given height in this column freezes during generation (and ice exists).</summary>
        public Func<int, bool> FreezesAt;
    }

    /// <summary>
    /// What a planned river does to one block column: how high solid ground stays, how high water stands and of what
    /// kind, whether the top of it is ice, where the bed is dressed and a waterfall hangs, and whether the column must be
    /// put back after vanilla's soil pass. It names no blocks, so it is decided and tested without the game; the chunk
    /// writer (<see cref="RiverCarverSystem"/>) picks the blocks.
    /// </summary>
    public struct ColumnOutcome
    {
        /// <summary>
        /// Water surface slope from which a reach counts as rapids. Source: Montgomery and Buffington (1997),
        /// "Channel-reach morphology in mountain drainage basins", GSA Bulletin 109(5): step-pool and cascade reaches
        /// have slopes above about 3%.
        /// </summary>
        public const double RapidsSlope = 0.03;

        /// <summary>Share of channel columns in rapids that get a boulder. Not in the source; chosen to read as broken water.</summary>
        public const double BoulderChance = 0.08;

        /// <summary>Smallest rise, in blocks, from a column's water to a neighbouring channel's that hangs a waterfall.</summary>
        public const int FallStep = 2;

        public ColumnChange Change;

        /// <summary>The river the column was decided from (its flow direction turns the water; its point gives the bed's flow speed).</summary>
        public RiverColumn River;

        /// <summary>Top solid block after the river (the ground's own height where it is not changed).</summary>
        public int SolidTop;

        /// <summary>Top water block, or -1 for no water.</summary>
        public int WaterTop;

        public WaterKind Water;

        /// <summary>The top water block is ice.</summary>
        public bool IceOnTop;

        /// <summary>Blocks between the ground and <see cref="SolidTop"/> and <see cref="WaterTop"/> are rewritten.</summary>
        public bool Reshape;

        /// <summary>The top bed blocks below <see cref="SolidTop"/> become loose gravel or sand of their own rock.</summary>
        public bool DressBed;

        /// <summary>A boulder of the bed's rock stands on the bed here, if that rock has loose kinds.</summary>
        public bool BoulderSpot;

        /// <summary>The top water block is laid again (as ice where <see cref="IceOnTop"/>) unless a boulder fills it.</summary>
        public bool LayTop;

        /// <summary>
        /// A channel column that may hang a waterfall: <see cref="WithFall"/> sets <see cref="FallTo"/> from the
        /// neighbouring channel's water.
        /// </summary>
        public bool MayFall;

        /// <summary>Falling water rises from above <see cref="WaterTop"/> to this height (or to the first block in the way); -1 for none.</summary>
        public int FallTo;

        /// <summary>Lake water above the column's new top is taken away up to this height; -1 for none.</summary>
        public int ClearTo;

        /// <summary>The bed is below sea level, so the column is put back after vanilla's soil pass (<see cref="RiverRefillSystem"/>).</summary>
        public bool Sunken;

        /// <summary>A bare gravel bar of a braided reach: the soil laid on it later is taken off again (<see cref="RiverRefillSystem"/>).</summary>
        public bool GravelBar;

        /// <summary>Size, in blocks, of the patches in which gravel bars stand at the water's level or a block above it. Not in a source.</summary>
        private const double BarPatch = 24;

        /// <summary>Share of a braided bed whose bars have grown a block higher and green over. Not in a source.</summary>
        private const double OldBarShare = 0.4;

        private static readonly (int Dx, int Dz)[] Sides = { (1, 0), (-1, 0), (0, 1), (0, -1) };

        /// <summary>No river change: the column stays as vanilla left it.</summary>
        public static ColumnOutcome Unchanged(int groundY)
        {
            return new ColumnOutcome { Change = ColumnChange.None, SolidTop = groundY, WaterTop = -1, FallTo = -1, ClearTo = -1 };
        }

        /// <summary>The writer must read <see cref="ColumnRead.SaltAtSeaLevel"/> for this column.</summary>
        public static bool NeedsSeaCheck(int groundY, ColumnRules rules)
        {
            return rules.OpenSeaMouths && groundY < rules.SeaLevel - 1;
        }

        /// <summary>Whether a boulder sits in this column of a rapid reach; fixed by position so it never depends on generation order.</summary>
        public static bool HasBoulder(int seed, int x, int z, double slope)
        {
            return slope >= RapidsSlope && ValueNoise.Hash(seed + 31, x, z) < BoulderChance;
        }

        /// <summary>
        /// The whole outcome for a column of a planned tile: finds the river reaching it (as far out as small ponds are
        /// filled, where they are), decides, and hangs a waterfall where a neighbouring channel's water is higher.
        /// </summary>
        public static ColumnOutcome At(RiverTile tile, ColumnRead read, ColumnRules rules)
        {
            if (NeedsSeaCheck(read.GroundY, rules) && read.SaltAtSeaLevel)
            {
                return Unchanged(read.GroundY);
            }

            bool fillHere = rules.FillPonds && read.GroundY < rules.SeaLevel - 1 && !PondFill.InKeptLake(tile, rules.Seed, read.X, read.Z, rules.FeatheredFill);
            double fillReach = fillHere ? PondFill.ReachAt(rules.Seed, read.X, read.Z, rules.FeatheredFill) : 0;
            RiverColumn river = tile.Query(read.X, read.Z, fillHere ? fillReach : ChannelShape.BankReach);
            if (fillHere && river.Found && river.DistanceFromEdge > fillReach)
            {
                fillHere = false;
            }

            double slope = river.Found ? tile.Slope[river.Point] : 0;
            ColumnOutcome outcome = Decide(read, river, slope, fillHere, rules);
            if (outcome.MayFall)
            {
                return outcome.WithFall(HighestBeside(tile, read, outcome.WaterTop), rules.TopY);
            }

            if (rules.HeldLips && river.Gorge && !river.InChannel && outcome.Change == ColumnChange.Carve)
            {
                outcome.SolidTop = Math.Min(rules.TopY, HighestBeside(tile, read, outcome.SolidTop));
            }

            return outcome;
        }

        /// <summary>The highest water of the channels touching a column, or <paramref name="least"/> where none is higher.</summary>
        private static int HighestBeside(RiverTile tile, ColumnRead read, int least)
        {
            int highest = least;
            foreach ((int dx, int dz) in Sides)
            {
                RiverColumn next = tile.Query(read.X + dx, read.Z + dz);
                if (next.InChannel && !next.InLake)
                {
                    highest = Math.Max(highest, next.WaterY);
                }
            }

            return highest;
        }

        /// <summary>
        /// Hangs falling water over a channel column whose neighbour's water stands <see cref="FallStep"/> or more blocks
        /// higher (the lip of a step), up to the lip's level, so the stream pours over the step.
        /// </summary>
        public readonly ColumnOutcome WithFall(int lip, int topY)
        {
            ColumnOutcome result = this;
            result.FallTo = MayFall && lip - WaterTop >= FallStep ? Math.Min(lip, topY) : -1;
            return result;
        }

        /// <summary>
        /// Decides a column from the river reaching it (<paramref name="slope"/> is the water surface slope at the river's
        /// nearest point; <paramref name="fillHere"/> says the column is a small pond within fill reach of a flowing
        /// river). Waterfalls are left to <see cref="WithFall"/>.
        /// </summary>
        public static ColumnOutcome Decide(ColumnRead read, RiverColumn river, double slope, bool fillHere, ColumnRules rules)
        {
            int groundY = read.GroundY;
            if (NeedsSeaCheck(groundY, rules) && read.SaltAtSeaLevel)
            {
                // The sea: the river has reached it, and nothing of the river (water, bed or banks) goes into it.
                return Unchanged(groundY);
            }

            ColumnOutcome unchanged = Unchanged(groundY);
            unchanged.River = river;
            if (rules.RaisedLakes && MeetsRaisedLake(read, river, rules.SeaLevel))
            {
                // A lake above sea level that the river runs into, across or out of at its own level: the lake stays.
                return unchanged;
            }

            bool underLake = rules.WholeLakes && read.RainY > groundY && groundY >= rules.SeaLevel - 1;
            if (underLake && river.Found && river.UnderLake)
            {
                // The river's course runs under this lake, far below its surface: no channel or banks through the lake.
                return unchanged;
            }

            Shape shape = Shape.Decide(river, groundY, rules.SeaLevel, rules.PondBanks, fillHere, rules.MarshFlow, rules.OpenIntoWater, rules.OpenLakeMouths, BarRise(read, river, rules));
            if (rules.BankedLakes && read.RainY > groundY && groundY >= rules.SeaLevel - 1 && river.Found && !river.InChannel && !river.InLake)
            {
                // A lake of the mod's own land beside the river, above the sea: the planner does not see it, so its edge
                // would stand on the river's bank. Ground fills it up to its surface there, a bank that holds the rest of
                // the lake back from the river.
                ColumnOutcome bank = unchanged;
                bank.Change = ColumnChange.LakeBank;
                bank.SolidTop = Math.Min(Math.Max(shape.SolidTop, read.RainY), rules.TopY);
                bank.Reshape = true;
                return bank;
            }

            if (shape.KeepUnderwater)
            {
                // Already under a pond: nothing to cut, but the water must survive vanilla's soil pass.
                ColumnOutcome pond = unchanged;
                pond.Change = ColumnChange.KeepPond;
                pond.WaterTop = Math.Min(shape.WaterTop, rules.TopY);
                pond.Water = Kind(river, shape.StillWater, slope, rules);
                pond.IceOnTop = read.FreezesAt(pond.WaterTop);
                pond.Sunken = true;
                if (!shape.StillWater && pond.WaterTop > groundY)
                {
                    // A pond on the river's course: cut its floor to the channel and give it the river's own loose bed,
                    // instead of vanilla's bare lake floor.
                    pond.SolidTop = Math.Clamp(shape.SolidTop, 1, groundY);
                    pond.Reshape = true;
                    pond.DressBed = true;
                    pond.BoulderSpot = Boulder(read, pond.SolidTop, pond.WaterTop, slope, rules);
                }

                return pond;
            }

            if (!shape.Changes(groundY))
            {
                return unchanged;
            }

            ColumnOutcome carve = unchanged;
            carve.Change = ColumnChange.Carve;
            carve.Reshape = true;
            carve.ClearTo = underLake ? read.RainY : -1;
            carve.SolidTop = Math.Clamp(shape.SolidTop, 1, rules.TopY);
            carve.WaterTop = Math.Min(shape.WaterTop, rules.TopY);
            carve.GravelBar = shape.BareBar;
            carve.Water = carve.WaterTop >= 0 ? Kind(river, shape.StillWater, slope, rules) : WaterKind.None;
            if (carve.WaterTop > carve.SolidTop)
            {
                carve.DressBed = true;
                carve.BoulderSpot = Boulder(read, carve.SolidTop, carve.WaterTop, slope, rules);
                carve.LayTop = true;
                carve.IceOnTop = read.FreezesAt(carve.WaterTop);
                carve.MayFall = rules.Waterfalls && !rules.VanillaWater && river.InChannel && !river.InLake;
                carve.Sunken = carve.SolidTop < rules.SeaLevel;
            }

            return carve;
        }

        /// <summary>
        /// Whether a column lies under a lake above sea level whose surface is within a block of the reaching river's water,
        /// so the river and the lake meet at one level. A river standing higher or lower beside a lake still gets a bank.
        /// </summary>
        public static bool MeetsRaisedLake(ColumnRead read, RiverColumn river, int seaLevel)
        {
            return river.Found && read.RainY > read.GroundY && read.GroundY >= seaLevel - 1 && Math.Abs(river.WaterY - read.RainY) <= 1;
        }

        /// <summary>
        /// How far the bar at a column of a braided bed rises over the water: old bars, away from the channels, stand a block
        /// high.
        /// </summary>
        private static int BarRise(ColumnRead read, RiverColumn river, ColumnRules rules)
        {
            bool old = river.NearBelt && river.DistanceFromEdge > ChannelShape.ShoreWidth
                && ValueNoise.Sample(rules.Seed + 671, read.X, read.Z, BarPatch) > 1 - OldBarShare;
            return old ? 1 : 0;
        }

        /// <summary>The water a river column holds: still on lakes and where the flow direction is unknown, rapid on steep reaches.</summary>
        private static WaterKind Kind(RiverColumn river, bool stillWater, double slope, ColumnRules rules)
        {
            if (rules.VanillaWater)
            {
                return WaterKind.VanillaStill;
            }

            if (stillWater || river.Oxbow || (river.FlowX == 0 && river.FlowZ == 0))
            {
                return WaterKind.Still;
            }

            return slope >= RapidsSlope ? WaterKind.Rapid : WaterKind.Calm;
        }

        /// <summary>
        /// A boulder stands in a rapid reach where the water is deep enough: with hill streams it needs two blocks, so it
        /// never takes the whole of a shallow stream's water.
        /// </summary>
        private static bool Boulder(ColumnRead read, int bedTop, int waterTop, double slope, ColumnRules rules)
        {
            return bedTop + (rules.HillStreams ? 2 : 1) <= waterTop && HasBoulder(rules.Seed, read.X, read.Z, slope);
        }

        /// <summary>The channel's own cut or fill at a column: its new top solid block and its water, before the special cases.</summary>
        private struct Shape
        {
            public int SolidTop;
            public int WaterTop;
            public bool KeepUnderwater;
            public bool StillWater;
            public bool OnBar;
            public bool BareBar;

            public readonly bool Changes(int groundY)
            {
                return SolidTop != groundY || WaterTop >= 0 || OnBar;
            }

            /// <summary>
            /// Inside the channel the ground is cut (or built up) to the bed and filled with water. Channel columns whose
            /// ground is already under a pond or lake are left as they are but kept under water. Where the plan has the
            /// river crossing a lake, the lake's surface level is used and the lake shores are not cut. Beside the
            /// channel the valley sides are cut back to a slope, and ground lower than the water right at the edge is
            /// raised into a bank. With pondBanks, the same goes for a pond beside a flowing river: its edge next to the
            /// channel is built up into a bank, so the still pond and the moving river stay apart. With fillPonds (the
            /// column is a small pond within reach of a flowing river), the pond is filled in with ground level with the
            /// river's water. With openIntoWater, neither is done: standing water beside the channel stays, and the river
            /// opens into it. With openLakeMouths alone, that only goes for a lake's own water where the river runs on across
            /// its shallows to the real shore (keepNearShoreWater). On the bed of a braided reach the ground between its
            /// channels becomes bars, barRise blocks above the water.
            /// </summary>
            public static Shape Decide(RiverColumn river, int groundY, int seaLevel, bool pondBanks, bool fillPonds, bool keepNearShoreWater, bool openIntoWater, bool openLakeMouths, int barRise)
            {
                var result = new Shape { SolidTop = groundY, WaterTop = -1 };
                if (!river.Found)
                {
                    return result;
                }

                int lakeLevel = seaLevel - 1;
                bool lakeShallows = false;
                if (river.JoinsWater && river.InLake && river.NearShore && (groundY >= lakeLevel || keepNearShoreWater))
                {
                    // The plan put the shore here but the real ground may still be land: keep cutting the river, at the
                    // lake's level, until it meets the real water. Ground under water now can still be raised later by
                    // the soil pass in dry climates, so with keepNearShoreWater it is kept under flowing water too.
                    lakeShallows = groundY < lakeLevel;
                    river.InLake = false;
                    river.JoinsWater = false;
                    river.WaterY = Math.Max(river.WaterY, lakeLevel);
                }

                if (river.JoinsWater && river.InLake)
                {
                    // The river has reached a lake or the sea: the water there is vanilla's own and stays so (no river
                    // water laid through the sea), and land between two stretches of it stays as it is.
                    return result;
                }

                if (groundY < lakeLevel)
                {
                    if (river.InChannel)
                    {
                        result.WaterTop = lakeLevel;
                        result.KeepUnderwater = true;
                        result.StillWater = river.InLake;
                        if (!river.InLake)
                        {
                            // A pond the river runs through: deepen its floor to the channel's own shape, so the bed has
                            // no ridges where the pond is shallower than the river.
                            result.SolidTop = Math.Min(groundY, ChannelShape.BedTop(river.Distance, river.HalfWidth, lakeLevel, river.Depth));
                        }
                    }
                    else if (openIntoWater || (openLakeMouths && lakeShallows))
                    {
                        // Beside the channel in a pond's or lake's own water: the water stays, so the river opens into it.
                    }
                    else if (fillPonds && !river.InLake)
                    {
                        // A small pond beside a flowing river: filled in, level with the river's water.
                        result.SolidTop = Math.Max(lakeLevel, river.WaterY);
                    }
                    else if (pondBanks && !river.InLake && river.DistanceFromEdge <= ChannelShape.PondBankReach)
                    {
                        // A pond beside a flowing river: a bank of the pond's own floor, level with the river's water.
                        result.SolidTop = Math.Max(lakeLevel, river.WaterY);
                    }

                    return result;
                }

                if (river.InChannel)
                {
                    int waterY = river.InLake ? lakeLevel : river.WaterY;
                    result.SolidTop = ChannelShape.BedTop(river.Distance, river.HalfWidth, waterY, river.Depth);
                    result.WaterTop = waterY;
                    return result;
                }

                if (river.InLake)
                {
                    return result;
                }

                if (river.NearBelt && river.BeltEdge <= 0)
                {
                    // Between the channels of a braided reach: a bar, level with the water or a block above it.
                    // Right beside a channel it is never lower than that channel's own water.
                    int level = river.DistanceFromEdge <= ChannelShape.LeveeReach ? Math.Max(river.WaterY, river.BeltWaterY) : river.BeltWaterY;
                    result.SolidTop = level + barRise;
                    result.OnBar = true;
                    result.BareBar = barRise == 0;
                    return result;
                }

                if (river.NearBelt && groundY < river.BeltWaterY && river.BeltEdge <= ChannelShape.LeveeReach)
                {
                    result.SolidTop = river.BeltWaterY;
                    return result;
                }

                int beltBank = river.NearBelt ? ChannelShape.BankTop(river.BeltEdge, river.BeltWaterY) : int.MaxValue;
                groundY = Math.Min(groundY, beltBank);
                result.SolidTop = groundY;
                double fromEdge = river.DistanceFromEdge;
                if (fromEdge > ChannelShape.BankReach)
                {
                    return result;
                }

                if (groundY < river.WaterY && fromEdge <= ChannelShape.LeveeReach)
                {
                    result.SolidTop = river.WaterY;
                    return result;
                }

                result.SolidTop = Math.Min(groundY, river.Gorge ? ChannelShape.GorgeBankTop(fromEdge, river.WaterY) : ChannelShape.BankTop(fromEdge, river.WaterY));
                return result;
            }
        }
    }
}
