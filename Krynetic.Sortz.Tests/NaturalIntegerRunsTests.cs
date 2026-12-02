using System.Numerics;
using Xunit;

namespace Krynetic.Sortz.Tests;

public sealed class NaturalIntegerRunsTests
{
    [Theory]
    [InlineData(1024, 512, 2, false)]
    [InlineData(1031, 561, 3, false)]
    [InlineData(4097, 2048, 2, false)]
    [InlineData(4097, 2048, 2, true)]
    public void SortsRisingAndFallingRuns(int length, int split, int step, bool addDisorder)
    {
        Verify<int>(length, split, step, addDisorder);
        Verify<uint>(length, split, step, addDisorder);
        Verify<long>(length, split, step, addDisorder);
        Verify<ulong>(length, split, step, addDisorder);
    }

    private static void Verify<T>(int length, int split, int step, bool addDisorder)
        where T : unmanaged, IBinaryInteger<T>
    {
        var values = new T[length + 2];
        values[0] = values[^1] = T.CreateTruncating(42);
        Span<T> input = values.AsSpan(1, length);
        for (int i = 0; i < split; i++)
            input[i] = T.CreateTruncating(step * i);
        for (int i = split; i < input.Length; i++)
            input[i] = T.CreateTruncating(2 * (input.Length - 1 - i) + 1);
        if (addDisorder)
            (input[100], input[101]) = (input[101], input[100]);

        T[] expected = input.ToArray();
        Array.Sort(expected);
        Sortz.Sort(input);
        Assert.True(input.SequenceEqual(expected));
        Assert.Equal(T.CreateTruncating(42), values[0]);
        Assert.Equal(T.CreateTruncating(42), values[^1]);
    }
}
