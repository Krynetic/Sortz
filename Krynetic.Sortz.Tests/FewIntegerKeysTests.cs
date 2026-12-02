using System.Numerics;
using Xunit;

namespace Krynetic.Sortz.Tests;

public sealed class FewIntegerKeysTests
{
    [Theory]
    [InlineData(2, 128, false)]
    [InlineData(2, 256, false)]
    [InlineData(2, 1025, false)]
    [InlineData(2, 1025, true)]
    [InlineData(2, 1040, true)]
    [InlineData(8, 1024, false)]
    [InlineData(8, 4096, false)]
    [InlineData(8, 10001, false)]
    [InlineData(8, 10001, true)]
    [InlineData(8, 10016, true)]
    public void SortsFewKeysAndHandlesUnexpectedFinalKey(int keyCount, int length, bool addOutlier)
    {
        Verify<int>(keyCount, length, addOutlier);
        Verify<uint>(keyCount, length, addOutlier);
        Verify<long>(keyCount, length, addOutlier);
        Verify<ulong>(keyCount, length, addOutlier);
    }

    private static void Verify<T>(int keyCount, int length, bool addOutlier)
        where T : unmanaged, IBinaryInteger<T>, IMinMaxValue<T>
    {
        T[] candidates = [T.MaxValue, T.MinValue, T.One, T.CreateTruncating(-19),
            T.CreateTruncating(29), T.CreateTruncating(65536), T.CreateTruncating(-1024),
            T.CreateTruncating(999)];
        var random = new Random(42);
        var values = new T[length + 2];
        values[0] = values[^1] = T.CreateTruncating(42);
        Span<T> input = values.AsSpan(1, length);
        for (int i = 0; i < input.Length; i++)
            input[i] = candidates[random.Next(keyCount)];

        // Exercise both key discovery and duplicate detection in the first vector.
        input[0] = candidates[0];
        input[1] = candidates[1];
        input[2] = candidates[0];
        if (keyCount == 8) candidates.AsSpan(2).CopyTo(input[3..]);
        if (addOutlier) input[^1] = T.CreateTruncating(123);

        T[] expected = input.ToArray();
        Array.Sort(expected);
        Sortz.Sort(input);
        Assert.True(input.SequenceEqual(expected));
        Assert.Equal(T.CreateTruncating(42), values[0]);
        Assert.Equal(T.CreateTruncating(42), values[^1]);
    }
}
