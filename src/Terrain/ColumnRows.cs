using System;
using System.Threading.Tasks;

namespace RealisticRivers.Terrain
{
    /// <summary>
    /// Runs the 32 rows of a chunk column side by side on a few threads, for terrain steps that read each block column on
    /// its own. These steps are on the chunk generation's critical path, so they keep the normal priority.
    /// </summary>
    internal static class ColumnRows
    {
        private const int Rows = 32;

        /// <summary>A quarter of the logical processors, 1 to 4.</summary>
        private static readonly ParallelOptions Few = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 4, 1, 4) };

        /// <summary>Runs <paramref name="body"/> for every row, 0 to 31, and returns when all are done.</summary>
        public static void For(Action<int> body)
        {
            if (Few.MaxDegreeOfParallelism == 1)
            {
                for (int row = 0; row < Rows; row++)
                {
                    body(row);
                }

                return;
            }

            Parallel.For(0, Rows, Few, body);
        }
    }
}
