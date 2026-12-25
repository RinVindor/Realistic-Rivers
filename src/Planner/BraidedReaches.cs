using System;
using System.Collections.Generic;
using RealisticRivers.Core;

namespace RealisticRivers.Planner
{
    /// <summary>
    /// Braided reaches: where a river runs steeply over a wide valley floor it drops more gravel than one channel can
    /// carry through, and splits into several shallow channels that part and meet again between gravel bars.
    /// Source: Leopold and Wolman (1957), "River channel patterns: braided, meandering and straight", USGS Professional
    /// Paper 282-B: channels are braided at slopes above 0.0125 Q^-0.44 (Q the bankfull discharge in m³/s; 0.06 Q^-0.44 in
    /// feet). The widths and lengths below are chosen for the game, not from a source.
    /// </summary>
    internal static class BraidedReaches
    {
        /// <summary>Smallest drainage, in km², of a river that braids: about 8 blocks wide.</summary>
        public const double MinAreaKm2 = 5;

        /// <summary>Steepest valley a river braids in; steeper ones are held in rock.</summary>
        private const double MaxSlope = 0.035;

        /// <summary>Bankfull flow over <see cref="RiverHydraulics.Discharge"/>, as for the depth of a full channel (<see cref="RiverHydraulics.BankfullDepthGain"/>).</summary>
        private const double BankfullShare = 3;

        /// <summary>Points either way over which the valley's slope is measured.</summary>
        private const int SlopeReach = 32;

        /// <summary>Half the width of a braided bed, in widths of the single channel, and its bounds in blocks.</summary>
        private const double BedWidths = 2.4;

        /// <summary>Least half width of a braided bed, in blocks.</summary>
        private const double MinHalfBed = 14;

        /// <summary>Greatest half width of a braided bed, in blocks.</summary>
        private const double MaxHalfBed = 60;

        /// <summary>Ground of the valley floor may lie this far above or below the water, in blocks, where bars are laid.</summary>
        private const int FloorAbove = 4;

        /// <summary>How far below the water the valley floor may lie where bars are laid, in blocks.</summary>
        private const int FloorBelow = 2;

        /// <summary>Points between two looks across the valley floor.</summary>
        private const int LookEvery = 3;

        /// <summary>Points either way over which the river's bends are evened out for the bed's middle line.</summary>
        private const int EvenReach = 20;

        /// <summary>Shortest braided reach, in points.</summary>
        private const int MinLength = 30;

        /// <summary>Points at each end over which the bed widens from the single channel.</summary>
        private const int EndEase = 10;

        /// <summary>Size, in blocks, of the stretches of country whose rivers braid and those whose do not, and the share that do.</summary>
        private const double CountryBlocks = 2500;

        /// <summary>Share of the country whose rivers may braid.</summary>
        private const double CountryShare = 0.6;

        /// <summary>Length of a side channel's swing across the bed, in half widths of the bed: it crosses at up to about 30 degrees.</summary>
        private const double SwingLength = 10;

        /// <summary>Width of the main channel in a braided reach, as a share of its single channel's.</summary>
        private const double MainShare = 0.65;

        public static void Split(RiverFormDraft draft)
        {
            foreach ((int start, int end) in draft.Courses())
            {
                int p = start + 1;
                while (p < end - 1)
                {
                    int from = p;
                    Bed[] beds = null;
                    if (Steep(draft, p, start, end))
                    {
                        (p, beds) = Reach(draft, p, start, end);
                    }

                    if (p - from >= MinLength)
                    {
                        SplitOne(draft, from, p, beds);
                    }

                    p = Math.Max(p, from) + 1;
                }
            }
        }

        /// <summary>Whether the river at a point is steep enough to braid, in country where rivers do.</summary>
        private static bool Steep(RiverFormDraft draft, int p, int start, int end)
        {
            RiverPoint point = draft[p];
            if (point.AreaKm2 < MinAreaKm2 || point.Gorge || !draft.Free(p))
            {
                return false;
            }

            int up = Math.Max(start, p - SlopeReach);
            int down = Math.Min(end - 1, p + SlopeReach);
            double slope = (draft[up].WaterY - draft[down].WaterY) / Math.Max(1.0, (down - up) * draft.World.SampleSpacing);
            double bankfull = BankfullShare * RiverHydraulics.Discharge(point.AreaKm2);
            return slope <= MaxSlope && slope >= 0.0125 * Math.Pow(bankfull, -0.44)
                && ValueNoise.Sample(draft.Seed + 611, point.X, point.Z, CountryBlocks) < CountryShare;
        }

        /// <summary>
        /// The end of the braided reach that starts at a point, one past its last, with the middle of its gravel bed and
        /// half the width the valley floor has room for at each of its points.
        /// </summary>
        private static (int End, Bed[] Beds) Reach(RiverFormDraft draft, int from, int start, int end)
        {
            int p = from;
            while (p < end - 1 && Steep(draft, p, start, end))
            {
                p++;
            }

            Bed[] beds = Middles(draft, from, p);
            for (int i = 0; i < beds.Length; i++)
            {
                beds[i].Half = i % LookEvery == 0 ? Room(draft, draft[from + i], beds[i]) : beds[i - 1].Half;
                if (beds[i].Half <= 0)
                {
                    return (from + i, beds);
                }
            }

            return (p, beds);
        }

        /// <summary>
        /// The middle line of a braided bed: the river's course with its bends evened out, since the bed runs down the valley
        /// and the channels wind about on it. It starts and ends on the river.
        /// </summary>
        private static Bed[] Middles(RiverFormDraft draft, int from, int to)
        {
            int count = to - from;
            var beds = new Bed[count];
            for (int i = 0; i < count; i++)
            {
                int reach = Math.Min(EvenReach, Math.Min(i, count - 1 - i));
                for (int j = i - reach; j <= i + reach; j++)
                {
                    beds[i].X += draft[from + j].X / (2 * reach + 1);
                    beds[i].Z += draft[from + j].Z / (2 * reach + 1);
                }
            }

            for (int i = 0; i < count; i++)
            {
                int before = Math.Max(0, i - 6);
                int after = Math.Min(count - 1, i + 6);
                double dx = beds[after].X - beds[before].X;
                double dz = beds[after].Z - beds[before].Z;
                double length = Math.Max(1e-6, Math.Sqrt(dx * dx + dz * dz));
                beds[i].AcrossX = -dz / length;
                beds[i].AcrossZ = dx / length;
            }

            return beds;
        }

        /// <summary>
        /// Half the width of the bed the valley floor has room for beside a point, or 0 where there is too little of it or
        /// the river itself runs outside it.
        /// </summary>
        private static double Room(RiverFormDraft draft, RiverPoint point, Bed bed)
        {
            double wanted = Math.Clamp(BedWidths * 2 * point.HalfWidth, MinHalfBed, MaxHalfBed);
            double off = Math.Sqrt(Math.Pow(point.X - bed.X, 2) + Math.Pow(point.Z - bed.Z, 2));
            double least = Math.Max(Math.Max(MinHalfBed * 0.7, 2.4 * point.HalfWidth), off + point.HalfWidth);
            wanted = Math.Max(wanted, off + point.HalfWidth + 2);
            double room = wanted;
            foreach (int side in new[] { 1, -1 })
            {
                for (double away = 0; away <= room + 4; away += 5)
                {
                    int? above = draft.Above(bed.X + bed.AcrossX * side * away, bed.Z + bed.AcrossZ * side * away, point.WaterY);
                    if (above == null || above > FloorAbove || above < -FloorBelow)
                    {
                        room = away - 5;
                        break;
                    }
                }
            }

            return room >= least && room <= MaxHalfBed + 2 * point.HalfWidth ? room : 0;
        }

        private static void SplitOne(RiverFormDraft draft, int from, int to, Bed[] beds)
        {
            int count = to - from;
            Narrow(beds, count);
            double middle = beds[count / 2].Half;
            int channels = middle < 22 ? 2 : middle < 38 ? 3 : 4;
            var lines = new List<RiverPoint[]>();
            for (int k = 0; k < channels; k++)
            {
                lines.Add(SideChannel(draft, from, beds, count, k, channels));
            }

            for (int i = 0; i < count; i++)
            {
                ref RiverPoint point = ref draft[from + i];
                double ease = Ease(i, count);
                point.Belt = (float)(point.HalfWidth + (beds[i].Half - point.HalfWidth) * ease);
                point.BeltX = point.X + (beds[i].X - point.X) * ease;
                point.BeltZ = point.Z + (beds[i].Z - point.Z) * ease;
                draft.Remember(new RiverPoint { X = point.BeltX, Z = point.BeltZ, HalfWidth = point.Belt });
                point.HalfWidth *= (float)(1 - (1 - MainShare) * ease);
            }

            foreach (RiverPoint[] line in lines)
            {
                draft.AddChain(line, ChainForm.SideChannel);
            }

            draft.Take(from, to - 1);
            draft.AddForm(new RiverForm(RiverFormKind.Braid, beds[count / 2].X, beds[count / 2].Z, count * draft.World.SampleSpacing, 2 * middle));
        }

        /// <summary>One side channel: it leaves the river at the top of the reach, swings across the bed, and joins it at the end.</summary>
        private static RiverPoint[] SideChannel(RiverFormDraft draft, int from, Bed[] beds, int count, int k, int channels)
        {
            RiverPoint first = draft[from];
            double share = 0.3 + 0.2 * draft.Chance(620 + k, first.X, first.Z);
            double phase = 2 * Math.PI * (k + 0.6 * draft.Chance(630 + k, first.X, first.Z)) / channels;
            double pace = 0.8 + 0.5 * draft.Chance(640 + k, first.X, first.Z);
            var line = new RiverPoint[count];
            for (int i = 0; i < count; i++)
            {
                RiverPoint point = draft[from + i];
                double half = Math.Max(1, point.HalfWidth * share);
                double swing = Math.Sin(phase) * 0.8 + 0.2 * Math.Sin(2.3 * phase + k);
                double ease = Ease(i, count);
                double offset = Math.Max(0, beds[i].Half - half - 1) * swing;
                point.X += (beds[i].X + beds[i].AcrossX * offset - point.X) * ease;
                point.Z += (beds[i].Z + beds[i].AcrossZ * offset - point.Z) * ease;
                point.HalfWidth = (float)half;
                point.AreaKm2 *= (float)(share * share);
                point.Depth = 1;
                point.Belt = 0;
                point.Velocity = (float)RiverHydraulics.Velocity(1, point.Slope);
                line[i] = point;

                // The swings come at uneven lengths.
                double uneven = 0.7 + 0.6 * ValueNoise.Sample(draft.Seed + 650 + k, point.X, point.Z, 3 * beds[i].Half);
                phase += 2 * Math.PI * draft.World.SampleSpacing / (SwingLength * beds[i].Half * pace * uneven);
            }

            return line;
        }

        /// <summary>Narrows a bed to the least room a few points either way, smoothed, so its edges run without jumps.</summary>
        private static void Narrow(Bed[] beds, int count)
        {
            var least = new double[count];
            for (int i = 0; i < count; i++)
            {
                least[i] = double.MaxValue;
                for (int j = Math.Max(0, i - LookEvery); j <= Math.Min(count - 1, i + LookEvery); j++)
                {
                    least[i] = Math.Min(least[i], beds[j].Half);
                }
            }

            for (int i = 0; i < count; i++)
            {
                int low = Math.Max(0, i - LookEvery);
                int high = Math.Min(count - 1, i + LookEvery);
                double sum = 0;
                for (int j = low; j <= high; j++)
                {
                    sum += least[j];
                }

                beds[i].Half = sum / (high - low + 1);
            }
        }

        private static double Ease(int i, int count)
        {
            double t = Math.Min(1, (double)Math.Min(i, count - 1 - i) / EndEase);
            return t * t * (3 - 2 * t);
        }

        /// <summary>The gravel bed beside one point: its middle, the direction across it, and half its width.</summary>
        private struct Bed
        {
            public double X;
            public double Z;
            public double AcrossX;
            public double AcrossZ;
            public double Half;
        }
    }
}
