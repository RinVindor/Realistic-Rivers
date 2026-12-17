using System;

namespace RealisticRivers.Core
{
    /// <summary>Where a block column lies relative to the nearest planned river.</summary>
    public struct RiverColumn
    {
        /// <summary>False when no river channel or bank reaches this column.</summary>
        public bool Found;

        /// <summary>Distance from the river's centre line, in blocks.</summary>
        public double Distance;

        public double HalfWidth;

        /// <summary>Top water block of the river here.</summary>
        public int WaterY;

        /// <summary>Channel depth on the centre line, in blocks.</summary>
        public int Depth;

        /// <summary>Index of the planned point the column is nearest to, in its tile.</summary>
        public int Point;

        /// <summary>
        /// True where the river runs through an existing lake or the sea: the plan's ground at both ends of the
        /// nearest stretch is under water, so the river is already there and nothing is carved.
        /// </summary>
        public bool InLake;

        /// <summary>
        /// True where a river that has reached a lake or the sea is not cut: across the water nothing is cut into the
        /// floor, and a short strip of land between two stretches of the same water (a spit the course weaves over)
        /// is left standing, so the river ends at the shore and leaves only where the water's outlet is.
        /// </summary>
        public bool JoinsWater;

        /// <summary>
        /// True on a stretch through a lake close to where the course enters or leaves the water: where the real ground
        /// there is land, the channel is still cut, at the lake's level, so the river reaches the water.
        /// </summary>
        public bool NearShore;

        /// <summary>Downstream direction of the nearest stretch of river (a unit vector; zero when unknown).</summary>
        public double FlowX;

        /// <summary>Downstream direction of the nearest stretch of river (a unit vector; zero when unknown).</summary>
        public double FlowZ;

        public bool InChannel => Found && Distance <= HalfWidth;

        /// <summary>Distance beyond the channel edge; 0 or less inside the channel.</summary>
        public double DistanceFromEdge => Distance - HalfWidth;
    }

    /// <summary>The change a river makes to one block column: its new top solid block and its water.</summary>
    public struct ColumnCarve
    {
        /// <summary>Top solid block after carving.</summary>
        public int SolidTop;

        /// <summary>Top water block, or -1 for no water.</summary>
        public int WaterTop;

        /// <summary>
        /// The column is a channel column that is already under water (a pond or lake below sea level). A pond's floor
        /// is only deepened to the channel's shape (a lake's is left alone), and the water must be put back after
        /// vanilla's soil pass, which raises such ground in dry climates and would otherwise leave a strip of land
        /// across the river.
        /// </summary>
        public bool KeepUnderwater;

        /// <summary>The water is still (a lake the river passes through) instead of flowing.</summary>
        public bool StillWater;

        public bool Changes(int groundY)
        {
            return SolidTop != groundY || WaterTop >= 0;
        }

        /// <summary>
        /// Decides how a column changes.
        /// Inside the channel the ground is cut (or built up) to the bed and filled with water. Channel columns whose
        /// ground is already under a pond or lake are left as they are but kept under water. Where the plan has the
        /// river crossing a lake, the lake's surface level is used and the lake shores are not cut.
        /// Beside the channel the valley sides are cut back to a slope, and ground lower than the water right at the
        /// edge is raised into a bank. With pondBanks, the same goes for a pond beside a flowing river: its edge next
        /// to the channel is built up into a bank, so the still pond and the moving river stay apart.
        /// </summary>
        /// With fillPonds (the caller has checked the column is a small pond within reach of a flowing river), the pond
        /// is filled in with ground level with the river's water.
        public static ColumnCarve Decide(RiverColumn river, int groundY, int seaLevel, bool pondBanks = false, bool fillPonds = false, bool keepNearShoreWater = false)
        {
            var result = new ColumnCarve { SolidTop = groundY, WaterTop = -1 };
            if (!river.Found)
            {
                return result;
            }

            int lakeLevel = seaLevel - 1;
            if (river.JoinsWater && river.InLake && river.NearShore && (groundY >= lakeLevel || keepNearShoreWater))
            {
                // The plan put the shore here but the real ground may still be land: keep cutting the river, at the
                // lake's level, until it meets the real water. Ground under water now can still be raised later by
                // the soil pass in dry climates, so with keepNearShoreWater it is kept under flowing water too.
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

            result.SolidTop = Math.Min(groundY, ChannelShape.BankTop(fromEdge, river.WaterY));
            return result;
        }
    }
}
