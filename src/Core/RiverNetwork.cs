using System.Collections.Generic;

namespace RealisticRivers.Core
{
    /// <summary>Turns routed drainage on a grid into river chains.</summary>
    public static class RiverNetwork
    {
        /// <summary>
        /// Splits every river cell (drainage at least <paramref name="minArea"/>, not an outlet) into chains. At each
        /// junction the branch with the larger drainage continues; the others end there. Chains are returned so that
        /// every chain comes after the chain it flows into.
        /// </summary>
        /// <param name="heads">Optional extra cells where streams start (see <see cref="ChannelHeads"/>); every cell
        /// downstream of one is a river cell too.</param>
        public static List<RiverChain> ExtractChains(int[] receivers, bool[] isWater, double[] area, double minArea, bool[] heads = null)
        {
            int count = receivers.Length;
            var isRiver = new bool[count];
            for (int i = 0; i < count; i++)
            {
                isRiver[i] = receivers[i] != FlowRouting.NoReceiver && area[i] >= minArea;
            }

            if (heads != null)
            {
                for (int start = 0; start < count; start++)
                {
                    int cell = start;
                    while (heads[start] && cell != FlowRouting.NoReceiver && receivers[cell] != FlowRouting.NoReceiver && !isRiver[cell] && (isWater == null || !isWater[cell]))
                    {
                        isRiver[cell] = true;
                        cell = receivers[cell];
                    }
                }
            }

            // The donor with the largest drainage continues through each cell; ties go to the lower index so the
            // result never depends on iteration order.
            var mainDonor = new int[count];
            var hasRiverDonor = new bool[count];
            for (int i = 0; i < count; i++)
            {
                mainDonor[i] = -1;
            }

            for (int i = 0; i < count; i++)
            {
                if (!isRiver[i])
                {
                    continue;
                }

                int receiver = receivers[i];
                hasRiverDonor[receiver] = true;
                int current = mainDonor[receiver];
                if (current < 0 || area[i] > area[current] || (area[i] == area[current] && i < current))
                {
                    mainDonor[receiver] = i;
                }
            }

            var chains = new List<RiverChain>();
            var owner = new int[count];
            for (int i = 0; i < count; i++)
            {
                owner[i] = -1;
            }

            for (int start = 0; start < count; start++)
            {
                if (!isRiver[start] || hasRiverDonor[start] && mainDonor[start] >= 0)
                {
                    continue;
                }

                var chain = new RiverChain();
                int chainIndex = chains.Count;
                int cell = start;
                while (true)
                {
                    chain.Cells.Add(cell);
                    owner[cell] = chainIndex;
                    int receiver = receivers[cell];
                    if (receiver == FlowRouting.NoReceiver)
                    {
                        break;
                    }

                    if (!isRiver[receiver])
                    {
                        chain.Cells.Add(receiver);
                        chain.EndsInWater = isWater != null && isWater[receiver];
                        break;
                    }

                    if (mainDonor[receiver] != cell)
                    {
                        chain.Cells.Add(receiver);
                        break;
                    }

                    cell = receiver;
                }

                chains.Add(chain);
            }

            // Parents: the chain that owns the cell this chain ends on.
            for (int i = 0; i < chains.Count; i++)
            {
                List<int> cells = chains[i].Cells;
                int last = cells[cells.Count - 1];
                int lastOwner = owner[last];
                chains[i].Parent = lastOwner != i ? lastOwner : -1;
            }

            return SortParentsFirst(chains);
        }

        private static List<RiverChain> SortParentsFirst(List<RiverChain> chains)
        {
            var children = new List<int>[chains.Count];
            var queue = new Queue<int>();
            for (int i = 0; i < chains.Count; i++)
            {
                children[i] = new List<int>();
            }

            for (int i = 0; i < chains.Count; i++)
            {
                if (chains[i].Parent < 0)
                {
                    queue.Enqueue(i);
                }
                else
                {
                    children[chains[i].Parent].Add(i);
                }
            }

            var newIndex = new int[chains.Count];
            var ordered = new List<RiverChain>(chains.Count);
            while (queue.Count > 0)
            {
                int index = queue.Dequeue();
                newIndex[index] = ordered.Count;
                ordered.Add(chains[index]);
                foreach (int child in children[index])
                {
                    queue.Enqueue(child);
                }
            }

            foreach (RiverChain chain in ordered)
            {
                if (chain.Parent >= 0)
                {
                    chain.Parent = newIndex[chain.Parent];
                }
            }

            return ordered;
        }
    }
}
