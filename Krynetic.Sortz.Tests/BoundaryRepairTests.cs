using System.Globalization;
using Xunit;

namespace Krynetic.Sortz.Tests;

public sealed class BoundaryRepairTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(17)]
    [InlineData(128)]
    [InlineData(1024)]
    [InlineData(10000)]
    public void FloatingNaNRunsAndSparseDisorderPreserveBits(int length)
    {
        var random = new Random(length);
        for (int pattern = 0; pattern < 5; pattern++)
        {
            float[] singles = Enumerable.Range(0, length).Select(i => i % 7 == 0
                ? BitConverter.Int32BitsToSingle(unchecked((int)(0x7f800001u + (uint)i) | (i % 2 == 0 ? int.MinValue : 0)))
                : i % 11 == 0 ? -0f : (float)(random.NextDouble() - .5)).ToArray();
            double[] doubles = Enumerable.Range(0, length).Select(i => i % 7 == 0
                ? BitConverter.Int64BitsToDouble(unchecked((long)(0x7ff0000000000001UL + (ulong)i) | (i % 2 == 0 ? long.MinValue : 0)))
                : i % 11 == 0 ? -0d : random.NextDouble() - .5).ToArray();
            Array.Sort(singles);
            Array.Sort(doubles);
            if (pattern == 1) { Array.Reverse(singles); Array.Reverse(doubles); }
            if (pattern == 2 || pattern == 3)
                for (int i = 0; i < Math.Max(1, length / (pattern == 2 ? 31 : 3)); i++)
                {
                    int x = random.Next(length), y = random.Next(length);
                    (singles[x], singles[y]) = (singles[y], singles[x]);
                    (doubles[x], doubles[y]) = (doubles[y], doubles[x]);
                }
            if (pattern == 4)
            {
                singles = singles.Where(x => !float.IsNaN(x)).Concat(singles.Where(float.IsNaN)).ToArray();
                doubles = doubles.Where(x => !double.IsNaN(x)).Concat(doubles.Where(double.IsNaN)).ToArray();
            }

            int[] singleBits = singles.Select(BitConverter.SingleToInt32Bits).OrderBy(x => x).ToArray();
            long[] doubleBits = doubles.Select(BitConverter.DoubleToInt64Bits).OrderBy(x => x).ToArray();
            Sortz.Sort(singles.AsSpan());
            Sortz.Sort(doubles.AsSpan());
            for (int i = 1; i < length; i++)
            {
                Assert.True(singles[i - 1].CompareTo(singles[i]) <= 0);
                Assert.True(doubles[i - 1].CompareTo(doubles[i]) <= 0);
            }
            Assert.Equal(singleBits, singles.Select(BitConverter.SingleToInt32Bits).OrderBy(x => x).ToArray());
            Assert.Equal(doubleBits, doubles.Select(BitConverter.DoubleToInt64Bits).OrderBy(x => x).ToArray());
        }
    }

    [Theory]
    [InlineData(64, true)]
    [InlineData(128, false)]
    [InlineData(1024, true)]
    [InlineData(1024, false)]
    [InlineData(10000, true)]
    [InlineData(10000, false)]
    public void StringEndpointRepairPreservesOrderAndPermutation(int length, bool ordinal)
    {
        var random = new Random(length);
        IComparer<string?> comparer = ordinal ? StringComparer.Ordinal : Comparer<string?>.Default;
        string?[] special = [null, "", "a", "A", "å", "ä", "é", "e\u0301", "a\0b", "ab", "😀", "\ud800"];
        foreach (string culture in new[] { "en-US", "sv-SE", "tr-TR" })
        {
            var previous = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                for (int pattern = 0; pattern < 4; pattern++)
                {
                    var values = Enumerable.Range(0, length).Select(i => i % 9 == 0
                        ? special[random.Next(special.Length)] : random.NextInt64().ToString("X16")).ToArray();
                    Array.Sort(values, comparer);
                    for (int i = 0; i < Math.Max(1, length / (pattern == 0 ? 31 : pattern == 1 ? 80 : 3)); i++)
                    {
                        int x = random.Next(length), y = random.Next(length);
                        (values[x], values[y]) = (values[y], values[x]);
                    }
                    if (pattern == 3) Array.Reverse(values, length / 4, length / 2);
                    var original = values.OrderBy(x => x, StringComparer.Ordinal).ToArray();
                    Sortz.Sort(values.AsSpan(), ordinal ? StringComparer.Ordinal : null);
                    for (int i = 1; i < length; i++) Assert.True(comparer.Compare(values[i - 1], values[i]) <= 0);
                    Assert.Equal(original, values.OrderBy(x => x, StringComparer.Ordinal).ToArray());
                }
            }
            finally { CultureInfo.CurrentCulture = previous; }
        }
    }
}
