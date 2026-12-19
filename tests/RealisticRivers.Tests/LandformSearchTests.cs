using System;
using RealisticRivers.Core;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>The search behind <c>/realisticrivers goto</c> on hand-made ground.</summary>
    public class LandformSearchTests
    {
        private const int Size = 81;
        private const int Room = 146;

        private static (float[] Heights, bool[] Wet) Flat(float height)
        {
            var heights = new float[Size * Size];
            Array.Fill(heights, height);
            return (heights, new bool[Size * Size]);
        }

        [Fact]
        public void FindsTheNearestSummitNotAShoulder()
        {
            (float[] h, bool[] wet) = Flat(10);
            void Cone(int cx, int cz, float top)
            {
                for (int z = 0; z < Size; z++)
                {
                    for (int x = 0; x < Size; x++)
                    {
                        double d = Math.Sqrt((x - cx) * (x - cx) + (z - cz) * (z - cz));
                        h[z * Size + x] = Math.Max(h[z * Size + x], (float)(top - 9 * d));
                    }
                }
            }

            Cone(60, 40, 110);
            Cone(25, 35, 90);
            Cone(50, 70, 40); // too low to count
            Assert.Equal((25, 35), LandformSearch.Nearest(h, wet, Size, Room, LandformSearch.Kind.Mountain));
        }

        [Fact]
        public void FindsAFlatTopThatStandsAboveTheLand()
        {
            (float[] h, bool[] wet) = Flat(10);
            for (int z = 20; z < 40; z++)
            {
                for (int x = 50; x < 70; x++)
                {
                    h[z * Size + x] = 60 + (x + z) % 3;
                }
            }

            (int X, int Z)? found = LandformSearch.Nearest(h, wet, Size, Room, LandformSearch.Kind.Plateau);
            Assert.NotNull(found);
            Assert.InRange(found.Value.X, 53, 66);
            Assert.InRange(found.Value.Z, 23, 36);

            // A high plain with nothing lower near it is not a plateau.
            (float[] plain, bool[] dry) = Flat(60);
            Assert.Null(LandformSearch.Nearest(plain, dry, Size, Room, LandformSearch.Kind.Plateau));
        }

        [Fact]
        public void FindsAValleyFloorBetweenRisingSides()
        {
            (float[] h, bool[] wet) = Flat(0);
            for (int z = 0; z < Size; z++)
            {
                for (int x = 0; x < Size; x++)
                {
                    // A valley running along z at x = 30, its floor falling gently to the south.
                    h[z * Size + x] = 20 + 8 * Math.Abs(x - 30) + 0.1f * (Size - z);
                }
            }

            (int X, int Z)? found = LandformSearch.Nearest(h, wet, Size, Room, LandformSearch.Kind.Valley);
            Assert.NotNull(found);
            Assert.Equal(30, found.Value.X);
        }

        [Fact]
        public void NeverChoosesWater()
        {
            (float[] h, bool[] wet) = Flat(-10);
            Array.Fill(wet, true);
            foreach (LandformSearch.Kind kind in Enum.GetValues<LandformSearch.Kind>())
            {
                Assert.Null(LandformSearch.Nearest(h, wet, Size, Room, kind));
            }
        }
    }
}
