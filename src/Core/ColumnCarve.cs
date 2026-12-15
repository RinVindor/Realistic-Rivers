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

        public bool Changes(int groundY)
        {
            return SolidTop != groundY || WaterTop >= 0;
        }

        /// <summary>
        /// Decides how a column changes. Columns whose ground is already under the sea or a lake are left alone.
        /// Inside the channel the ground is cut (or built up) to the bed and filled with water; beside it the valley
        /// sides are cut back to a slope, and ground lower than the water right at the edge is raised into a bank.
        /// </summary>
        public static ColumnCarve Decide(RiverColumn river, int groundY, int seaLevel)
        {
            var result = new ColumnCarve { SolidTop = groundY, WaterTop = -1 };
            if (!river.Found || groundY < seaLevel - 1)
            {
                return result;
            }

            if (river.InChannel)
            {
                result.SolidTop = ChannelShape.BedTop(river.Distance, river.HalfWidth, river.WaterY, river.Depth);
                result.WaterTop = river.WaterY;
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
