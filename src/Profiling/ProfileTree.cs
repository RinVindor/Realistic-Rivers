using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using Vintagestory.API.Common;

namespace RealisticRivers.Profiling
{
    /// <summary>
    /// Time summed over many server ticks or render frames, by the sections the game's own frame profiler
    /// (<see cref="FrameProfilerUtil"/>) splits each tick into: its ranges (<see cref="FrameProfilerUtil.Enter"/>) and
    /// marks (<see cref="FrameProfilerUtil.Mark(string)"/>), nested the way the game nests them.
    /// </summary>
    public sealed class ProfileTree
    {
        /// <summary>
        /// Most sections kept under one section. Some marks carry a type or code in their name; past this many the rest
        /// are summed under one "other" section so the tree cannot grow without end.
        /// </summary>
        private const int MaxChildren = 200;

        private const string OtherName = "(other)";

        private Dictionary<string, ProfileTree> children;

        public ProfileTree(string name)
        {
            Name = name;
        }

        public string Name { get; }

        /// <summary>Stopwatch ticks spent in this section, summed.</summary>
        public long Ticks { get; private set; }

        /// <summary>Times this section was entered, summed.</summary>
        public long Calls { get; private set; }

        public double Milliseconds => 1000.0 * Ticks / Stopwatch.Frequency;

        /// <summary>Adds one tick's breakdown, as the game left it in <see cref="FrameProfilerUtil.PrevRootEntry"/>.</summary>
        public void Add(ProfileEntryRange range)
        {
            if (range == null)
            {
                return;
            }

            Ticks += range.ElapsedTicks;
            Calls += Math.Max(1, range.CallCount);
            if (range.Marks != null)
            {
                foreach (KeyValuePair<string, ProfileEntry> mark in range.Marks)
                {
                    ProfileTree child = Child(mark.Key);
                    child.Ticks += mark.Value.ElapsedTicks;
                    child.Calls += mark.Value.CallCount;
                }
            }

            if (range.ChildRanges != null)
            {
                foreach (KeyValuePair<string, ProfileEntryRange> inner in range.ChildRanges)
                {
                    Child(inner.Key).Add(inner.Value);
                }
            }
        }

        private ProfileTree Child(string name)
        {
            children ??= new Dictionary<string, ProfileTree>();
            if (children.TryGetValue(name, out ProfileTree child))
            {
                return child;
            }

            if (children.Count >= MaxChildren && name != OtherName)
            {
                return Child(OtherName);
            }

            child = new ProfileTree(name);
            children[name] = child;
            return child;
        }

        /// <summary>
        /// The sections as an indented list, largest first, leaving out any below <paramref name="minShare"/> of the whole
        /// tree. With <paramref name="per"/> above 1, times are also given per tick (the tree's sum divided by it).
        /// </summary>
        public string Render(double minShare, int maxDepth, long per = 1, string indent = "  ")
        {
            var report = new StringBuilder();
            double floor = Ticks * minShare;
            Render(report, floor, maxDepth, per, indent);
            return report.ToString();
        }

        private void Render(StringBuilder report, double floor, int depthLeft, long per, string indent)
        {
            report.Append(indent).Append($"{Milliseconds:0.0} ms");
            if (per > 1)
            {
                report.Append($" ({Milliseconds / per:0.00} ms per tick)");
            }

            report.Append(Calls > 1 ? $", {Calls} calls: " : ": ").AppendLine(Name);
            if (children == null || depthLeft <= 0)
            {
                return;
            }

            foreach (ProfileTree child in children.Values.Where(child => child.Ticks >= floor).OrderByDescending(child => child.Ticks))
            {
                child.Render(report, floor, depthLeft - 1, per, indent + "  ");
            }
        }

        /// <summary>
        /// The innermost sections, each with its whole path ("all/terrain/tesselate"), largest first: the places where the
        /// time was actually spent rather than the sections that only hold others.
        /// </summary>
        public List<(string Path, double Milliseconds, long Calls)> Leaves(int count)
        {
            var leaves = new List<(string Path, double Milliseconds, long Calls)>();
            CollectLeaves(Name, leaves);
            return leaves.OrderByDescending(leaf => leaf.Milliseconds).Take(count).ToList();
        }

        private void CollectLeaves(string path, List<(string Path, double Milliseconds, long Calls)> leaves)
        {
            if (children == null || children.Count == 0)
            {
                leaves.Add((path, Milliseconds, Calls));
                return;
            }

            // Time a range spent outside every section under it is its own, so it counts as a leaf too.
            long inChildren = children.Values.Sum(child => child.Ticks);
            if (Ticks - inChildren > 0)
            {
                leaves.Add((path + " (own)", 1000.0 * (Ticks - inChildren) / Stopwatch.Frequency, Calls));
            }

            foreach (ProfileTree child in children.Values)
            {
                child.CollectLeaves(path + "/" + child.Name, leaves);
            }
        }
    }
}
